using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using WowDi.Research.Families;

namespace WowDi.Research.Engine;

/// <summary>Isolation limits applied to every worker process (the request policy adds budget, cores and memory).</summary>
public sealed record IsolationLimits(
    double GraceSeconds=5,double HeartbeatTimeoutSeconds=3,long DiskQuotaBytes=256L<<20,int MaxConcurrentWorkers=2,
    double FallbackBudgetSeconds=5,double CpuFactor=1.5,bool AllowFaultInjection=false,double PollSeconds=0.05,double EscalationFactor=0);

/// <summary>How to start a worker: <c>FileName PrefixArgs... worker &lt;dir&gt; &lt;mode&gt;</c>.</summary>
public sealed record WorkerLauncher(string FileName,IReadOnlyList<string> PrefixArgs)
{
    /// <summary>The CLI assembly run through the dotnet host (tests: the CLI dll is copied next to the test assembly).</summary>
    public static WorkerLauncher ForDll(string dll)
    {
        var host=Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        if(string.IsNullOrEmpty(host)||!File.Exists(host))
            host=Environment.ProcessPath is {} pp&&Path.GetFileNameWithoutExtension(pp).Equals("dotnet",StringComparison.OrdinalIgnoreCase)?pp:"dotnet";
        return new(host,[dll]);
    }
    /// <summary>The current executable (CLI apphost) or, when hosted by dotnet, the entry assembly.</summary>
    public static WorkerLauncher Self(string entryDll)=>
        Environment.ProcessPath is {} pp&&!Path.GetFileNameWithoutExtension(pp).Equals("dotnet",StringComparison.OrdinalIgnoreCase)?new(pp,[]):ForDll(entryDll);
}

/// <summary>Measured life of one worker process.</summary>
public sealed record WorkerReport(string Mode,string Outcome,int? ExitCode,int Pid,double WallSeconds,double CpuSeconds,long PeakMemoryBytes,long DiskBytes,
    int Heartbeats,int JournalEntries,int JournalCorrupt,int LeftoverProcesses,string Detail);

public sealed record SupervisedDecision(DecisionResult Result,IReadOnlyList<WorkerReport> Workers,string Resolution);

/// <summary>Runs every request's mathematical engines in a separate worker process with its own wall/CPU/memory/disk
/// limits, heartbeat and process-tree kill, recovers journaled incumbents after crashes/kills, re-verifies every plan
/// exactly in the supervisor (workers are untrusted) and falls back to a cheap strategy in a fresh worker when the main
/// worker fails. A failing engine can therefore not take the supervisor down, and nothing a worker claims is accepted
/// without the supervisor's own exact check.</summary>
public sealed class Supervisor:IDisposable
{
    private readonly string _store;private readonly WorkerLauncher _launch;private readonly IsolationLimits _lim;
    private readonly StandaloneEngine _engine;private readonly SemaphoreSlim _slots;
    private readonly ConcurrentDictionary<string,CancellationTokenSource> _active=new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<int,Process> _live=new();
    /// <summary>Raised when a worker has started (request id, mode, pid) — used by tests to act on the real process.</summary>
    public event Action<string,string,int>? WorkerStarted;

    public Supervisor(string storeRoot,WorkerLauncher launcher,IsolationLimits? limits=null)
    {
        _store=storeRoot;_launch=launcher;_lim=limits??new();_engine=new StandaloneEngine(storeRoot);
        _slots=new SemaphoreSlim(_lim.MaxConcurrentWorkers);Directory.CreateDirectory(storeRoot);
    }

    public int LiveWorkers=>_live.Count;
    public bool Cancel(string requestId){if(!_active.TryGetValue(requestId,out var c))return false;c.Cancel();return true;}

    public SupervisedDecision Decide(byte[] request,string? fault=null,CancellationToken ct=default)=>DecideAsync(request,fault,ct).GetAwaiter().GetResult();

    public async Task<SupervisedDecision> DecideAsync(byte[] request,string? fault=null,CancellationToken ct=default)
    {
        var pre=_engine.Precheck(request,out var req);
        if(pre is not null)return new(pre,[],"precheck");
        var dir=Path.Combine(_store,req!.RequestId);
        using var cts=CancellationTokenSource.CreateLinkedTokenSource(ct);
        // one live request per id and immutable evidence: a reused id is refused, results can never be mixed
        if(!_active.TryAdd(req.RequestId,cts))return new(Refuse(req,"a request with this requestId is already running"),[],"duplicate");
        try
        {
            if(Directory.Exists(dir))return new(Refuse(req,"requestId already used (stored evidence is immutable)"),[],"duplicate");
            Directory.CreateDirectory(dir);File.WriteAllBytes(Path.Combine(dir,"request.json"),request);
            var reports=new List<WorkerReport>();var notes=new List<string>();FamilyRun? final=null;StageTimes times=new(0,0,0,0,0,0,0);
            var h=(IRecoverableHandler)_engine.Handler(req.Family)!;
            try{await _slots.WaitAsync(cts.Token);}
            catch(OperationCanceledException){return Done(req,dir,new(true,[],false,null,false,false,0,null,null,null,null,"cancelled before a worker was started"),times,reports,["cancelled while queued"],"cancelled");}
            string resolution;
            try
            {
                var mainFault=fault is {} mf&&mf.StartsWith("both:",StringComparison.Ordinal)?mf[5..]:fault;
                var (rep,env)=await RunWorker(dir,req,"main",req.Policy.BudgetSeconds,mainFault,cts.Token);reports.Add(rep);
                (final,var why)=Accept(req,h,rep,env);
                if(final is not null)
                {
                    times=env!.Times;resolution="worker result re-verified";
                    // escalation: a verified result below the requested evidence gets one more worker with a larger budget
                    if(_lim.EscalationFactor>1&&!cts.IsCancellationRequested&&Rank(final)<(int)req.Policy.RequiredEvidence&&final.Found&&final.ExactValid)
                    {
                        var (erep,eenv)=await RunWorker(dir,req,"escalation",req.Policy.BudgetSeconds*_lim.EscalationFactor,null,cts.Token);reports.Add(erep);
                        var (efinal,ewhy)=Accept(req,h,erep,eenv);
                        if(efinal is {Found:true,ExactValid:true}&&(Rank(efinal)>Rank(final)||Rank(efinal)==Rank(final)&&efinal.Objective<final.Objective))
                        {final=efinal with{Strategy="escalated: "+efinal.Strategy};times=eenv!.Times;resolution="escalated worker result re-verified";}
                        else notes.Add($"escalation worker: {erep.Outcome}{(ewhy is null?"":" ("+ewhy+")")}; evidence not improved");
                    }
                }
                else
                {
                    notes.Add($"main worker: {rep.Outcome}{(why is null?"":" ("+why+")")}");
                    if(Recover(req,h,dir,"main") is {} rec){final=rec;resolution="recovered journaled incumbent";}
                    else if(cts.IsCancellationRequested){resolution="cancelled";}
                    else
                    {
                        var fbFault=fault is {} f&&f.StartsWith("both:",StringComparison.Ordinal)?f[5..]:null;
                        var (frep,fenv)=await RunWorker(dir,req,"fallback",Math.Min(_lim.FallbackBudgetSeconds,req.Policy.BudgetSeconds),fbFault,cts.Token);reports.Add(frep);
                        (final,why)=Accept(req,h,frep,fenv);
                        if(final is not null){times=fenv!.Times;final=final with{Strategy="fallback: "+final.Strategy};resolution="fallback worker result re-verified";}
                        else
                        {
                            notes.Add($"fallback worker: {frep.Outcome}{(why is null?"":" ("+why+")")}");
                            final=Recover(req,h,dir,"fallback");resolution=final is null?"no verified plan":"recovered journaled fallback incumbent";
                        }
                    }
                }
            }
            finally{_slots.Release();}
            final??=new(true,[],false,null,false,false,0,null,null,null,null,cts.IsCancellationRequested?"cancelled; no verified incumbent had been journaled":"every worker failed and no verified incumbent was journaled");
            return Done(req,dir,final,times,reports,notes,resolution);
        }
        finally{_active.TryRemove(req.RequestId,out _);}
    }

    private SupervisedDecision Done(DecisionRequest req,string dir,FamilyRun run,StageTimes times,List<WorkerReport> reports,List<string> notes,string resolution)
    {
        File.WriteAllText(Path.Combine(dir,"worker-report.json"),JsonSerializer.Serialize(new{resolution,notes,workers=reports},Json.Options));
        // the exact plan the verdict refers to (re-verified by the supervisor): lets anyone re-check the decision later
        if(run.Found&&run.ExactValid&&run.Candidate is {} cand)File.WriteAllText(Path.Combine(dir,"decision-plan.json"),JsonSerializer.Serialize(cand,Json.Options));
        var artifacts=Directory.GetFiles(dir,"*",SearchOption.AllDirectories).Select(f=>Path.GetRelativePath(dir,f).Replace('\\','/')).Where(f=>f!="SHA256SUMS").OrderBy(f=>f,StringComparer.Ordinal).ToList();
        var note=notes.Count==0?null:"Isolation: "+string.Join("; ",notes)+$". Resolution: {resolution}.";
        var res=StandaloneEngine.Finish(req,run,times,artifacts,dir,note);
        return new(res,reports,resolution);
    }

    /// <summary>Evidence rank of a verified run (same order as <see cref="RequiredEvidence"/>): 5 proven, 4 certified gap, 3 feasible.</summary>
    private static int Rank(FamilyRun r)=>!r.Found||!r.ExactValid?0:r.Bound is {} b&&b<=r.Objective?(b==r.Objective?5:4):3;

    private static DecisionResult Refuse(DecisionRequest req,string why)=>
        new(req.RequestId,req.Family,Verdict.InputRejected,false,[why],null,null,null,null,null,null,false,Plan.StopRule,new(0,0,0,0,0,0,0),null,[],"Input rejected: "+why+".");

    /// <summary>Decides whether a worker's envelope can be used. Positive claims are re-verified exactly here; any
    /// mismatch (identity, plan, objective, bound above the objective) marks the worker as untrustworthy.</summary>
    private static (FamilyRun? Run,string? Why) Accept(DecisionRequest req,IRecoverableHandler h,WorkerReport rep,WorkerEnvelope? env)
    {
        if(rep.Outcome!="completed"||env is null)return (null,null);
        if(env.RequestId!=req.RequestId||env.Family!=req.Family||env.Mode!=rep.Mode)return (null,"envelope belongs to another request: rejected");
        var run=env.Run;
        if(!run.Accepted||run.OutOfScope||!run.Found)return (run,null);              // no positive claim to check
        if(!run.ExactValid)return (null,"worker reported its own candidate as invalid");
        if(run.Candidate is not {} cand)return (null,"worker claimed a plan without sending it");
        var chk=h.CheckPlan(req.Data,cand);
        if(!chk.Valid)return (null,"supervisor re-verification rejected the plan: "+chk.Detail);
        if(chk.Objective!=run.Objective)return (null,$"claimed objective {run.Objective} but the plan's exact objective is {chk.Objective}: forged or corrupted result rejected");
        if(run.Bound is {} b&&b>chk.Objective)return (null,$"claimed bound {b} exceeds the verified objective {chk.Objective}: rejected");
        return (run,null);
    }

    /// <summary>Best journaled incumbent that passes the supervisor's exact check (claims are ignored except for order).</summary>
    private static FamilyRun? Recover(DecisionRequest req,IRecoverableHandler h,string dir,string mode)
    {
        var (entries,corrupt)=JournalWriter.Read(Path.Combine(dir,mode,"journal.jsonl"));
        (JournalEntry E,PlanCheck C)? best=null;int rejected=0;
        foreach(var e in entries.OrderBy(e=>e.Claimed).ThenByDescending(e=>e.Seq).Take(64))
        {
            var c=h.CheckPlan(req.Data,e.Plan);
            if(!c.Valid){rejected++;continue;}
            if(best is null||c.Objective<best.Value.C.Objective)best=(e,c);
        }
        if(best is not {} b)return null;
        return new(true,[],false,$"recovered incumbent ({b.E.Stage})",true,true,b.C.Objective,null,null,null,null,
            $"recovered from the {mode} worker's journal (entry {b.E.Seq}; {entries.Count} intact, {corrupt} corrupt lines skipped, {rejected} entries failed re-verification); no certified bound")
            {Candidate=b.E.Plan};
    }

    /// <summary>Requests left without a result by a previous supervisor (crash, kill, power loss): kill any surviving
    /// worker tree recorded for them, recover the best verified journaled incumbent and finalise the evidence.</summary>
    public List<DecisionResult> RecoverIncomplete()
    {
        var done=new List<DecisionResult>();
        foreach(var dir in Directory.GetDirectories(_store).OrderBy(d=>d,StringComparer.Ordinal))
        {
            var id=Path.GetFileName(dir);
            if(_active.ContainsKey(id)||File.Exists(Path.Combine(dir,"result.json"))||!File.Exists(Path.Combine(dir,"request.json")))continue;
            var killed=0;
            foreach(var mode in new[]{"main","fallback"})killed+=KillRecorded(Path.Combine(dir,mode));
            var bytes=File.ReadAllBytes(Path.Combine(dir,"request.json"));
            if(_engine.Precheck(bytes,out var req) is {} pre||req is null)continue;
            var h=(IRecoverableHandler)_engine.Handler(req.Family)!;
            var run=Recover(req,h,dir,"main")??Recover(req,h,dir,"fallback")??new(true,[],false,null,false,false,0,null,null,null,null,"supervisor restarted; no verified incumbent had been journaled");
            done.Add(Done(req,dir,run,new(0,0,0,0,0,0,0),[],[$"supervisor restart: request found incomplete, {killed} surviving worker process(es) killed"],"recovered after supervisor restart").Result);
        }
        return done;
    }

    private static int KillRecorded(string modeDir)
    {
        var f=Path.Combine(modeDir,"pids.txt");if(!File.Exists(f))return 0;int n=0;
        foreach(var line in File.ReadAllLines(f))
        {
            var p=line.Split(' ');if(p.Length!=2||!int.TryParse(p[0],out var pid)||!long.TryParse(p[1],out var start))continue;
            if(OperatingSystem.IsLinux()){var pr=new ProcTree.Proc(pid,0,start);if(ProcTree.Alive(pr)){ProcTree.Kill(pr);n++;}}
            else try{var q=Process.GetProcessById(pid);if(q.StartTime.ToUniversalTime().Ticks==start){q.Kill(true);n++;}}catch(Exception ex) when(ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception){}
        }
        return n;
    }

    // ------------------------------------------------------------------------------------------ one worker process

    private async Task<(WorkerReport,WorkerEnvelope?)> RunWorker(string dir,DecisionRequest req,string mode,double budget,string? fault,CancellationToken ct)
    {
        var modeDir=Path.Combine(dir,mode);Directory.CreateDirectory(modeDir);
        File.WriteAllText(Path.Combine(modeDir,"job.json"),JsonSerializer.Serialize(new WorkerJob(req.RequestId,req.Family,mode,budget,fault),Json.Options));
        var pol=req.Policy;long memLimit=(long)pol.MemoryMb<<20;
        var psi=new ProcessStartInfo(_launch.FileName){UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true};
        foreach(var a in _launch.PrefixArgs)psi.ArgumentList.Add(a);
        psi.ArgumentList.Add("worker");psi.ArgumentList.Add(dir);psi.ArgumentList.Add(mode);
        psi.Environment["DOTNET_GCHeapHardLimit"]=Math.Max(64L<<20,memLimit*6/10).ToString("X",CultureInfo.InvariantCulture);   // managed share
        psi.Environment["DOTNET_PROCESSOR_COUNT"]=pol.Cores.ToString(CultureInfo.InvariantCulture);
        psi.Environment["DOTNET_gcServer"]="0";
        psi.Environment["DOTNET_DbgEnableMiniDump"]="0";
        if(_lim.AllowFaultInjection)psi.Environment[EngineWorker.FaultSwitch]="1";else psi.Environment.Remove(EngineWorker.FaultSwitch);

        var sw=Stopwatch.StartNew();Process p;WinJob? job=null;
        try{p=Process.Start(psi)!;}
        catch(Exception ex) when(ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {return (new(mode,"start-failed",null,0,0,0,0,0,0,0,0,0,ex.Message),null);}
        using var _p=p;_live[p.Id]=p;
        long start=0;
        try
        {
            if(OperatingSystem.IsWindows()){job=new WinJob(memLimit);job.Assign(p);}
            try{p.PriorityClass=ProcessPriorityClass.BelowNormal;}catch(Exception ex) when(ex is System.ComponentModel.Win32Exception or InvalidOperationException){}
            start=OperatingSystem.IsLinux()?ProcTree.Stat(p.Id)?.Start??0:p.StartTime.ToUniversalTime().Ticks;
            File.WriteAllText(Path.Combine(modeDir,"pids.txt"),$"{p.Id} {start}\n");
        }
        catch(Exception ex) when(ex is System.ComponentModel.Win32Exception or InvalidOperationException){}
        WorkerStarted?.Invoke(req.RequestId,mode,p.Id);

        int beats=0;bool doneLine=false,eof=false;var lastBeat=Stopwatch.StartNew();var eofAt=Stopwatch.StartNew();
        var stderr=new StringBuilder();
        var outTask=Task.Run(async()=>
        {
            try{string? l;while((l=await p.StandardOutput.ReadLineAsync())!=null){if(l=="HB"){Interlocked.Increment(ref beats);lastBeat.Restart();}else if(l=="DONE")doneLine=true;}}
            catch(Exception ex) when(ex is IOException or ObjectDisposedException or InvalidOperationException){}
            eofAt.Restart();eof=true;
        });
        var errTask=Task.Run(async()=>
        {
            var buf=new char[4096];
            try{int n;while((n=await p.StandardError.ReadAsync(buf))>0)lock(stderr){stderr.Append(buf,0,n);if(stderr.Length>8192)stderr.Remove(0,stderr.Length-8192);}}
            catch(Exception ex) when(ex is IOException or ObjectDisposedException or InvalidOperationException){}
        });

        string? killReason=null;long peak=0,disk=0;double cpu=0;var tree=new List<ProcTree.Proc>();var lastTree=Stopwatch.StartNew();var lastDisk=Stopwatch.StartNew();
        double deadline=budget+_lim.GraceSeconds,cpuLimit=Math.Max(1,pol.Cores)*deadline*_lim.CpuFactor+2;
        while(!p.HasExited)
        {
            try{await Task.Delay(TimeSpan.FromSeconds(_lim.PollSeconds),ct);}catch(OperationCanceledException){killReason??="cancelled";}
            if(p.HasExited)break;
            if(killReason is null)
            {
                if(OperatingSystem.IsLinux()&&lastTree.Elapsed.TotalSeconds>=0.5)
                {
                    lastTree.Restart();var desc=ProcTree.Descendants(p.Id);
                    foreach(var d in desc)if(!tree.Contains(d))tree.Add(d);
                    try{File.WriteAllLines(Path.Combine(modeDir,"pids.txt"),new[]{$"{p.Id} {start}"}.Concat(tree.Select(t=>$"{t.Pid} {t.Start}")));}catch(IOException){}
                }
                long mem=OperatingSystem.IsLinux()?ProcTree.RssBytes(p.Id)+tree.Where(ProcTree.Alive).Sum(t=>ProcTree.RssBytes(t.Pid)):SafeWs(p);
                peak=Math.Max(peak,mem);
                try{cpu=p.TotalProcessorTime.TotalSeconds;}catch(InvalidOperationException){}
                if(lastDisk.Elapsed.TotalSeconds>=0.25){lastDisk.Restart();disk=DirSize(modeDir);}
                if(ct.IsCancellationRequested)killReason="cancelled";
                else if(sw.Elapsed.TotalSeconds>deadline)killReason="killed-deadline";
                else if(mem>memLimit)killReason="killed-memory";
                else if(disk>_lim.DiskQuotaBytes)killReason="killed-disk";
                else if(cpu>cpuLimit)killReason="killed-cpu";
                else if(eof&&!doneLine&&eofAt.Elapsed.TotalSeconds>1)killReason="killed-connection-lost";
                else if(!doneLine&&lastBeat.Elapsed.TotalSeconds>_lim.HeartbeatTimeoutSeconds)killReason="killed-unresponsive";
            }
            if(killReason is not null){KillTree(p,job,tree);break;}
        }
        try{await p.WaitForExitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));}catch(TimeoutException){KillTree(p,job,tree);}
        await Task.WhenAny(Task.WhenAll(outTask,errTask),Task.Delay(2000));
        var wall=sw.Elapsed.TotalSeconds;int? code=p.HasExited?p.ExitCode:null;
        if(OperatingSystem.IsWindows()&&job is not null)peak=Math.Max(peak,job.PeakMemory);
        // leftovers: every process ever seen in the worker's tree must be gone (Linux), or the job must be empty (Windows)
        await Task.Delay(100);
        int leftover=OperatingSystem.IsLinux()?tree.Count(ProcTree.Alive):job is not null?Math.Max(0,job.ActiveProcesses):0;
        if(leftover>0){foreach(var t in tree)ProcTree.Kill(t);job?.Terminate();await Task.Delay(100);leftover=OperatingSystem.IsLinux()?tree.Count(ProcTree.Alive):job is not null?Math.Max(0,job.ActiveProcesses):0;}
        job?.Dispose();_live.TryRemove(p.Id,out _);
        foreach(var tmp in Directory.GetFiles(modeDir,"*.tmp"))try{File.Delete(tmp);}catch(IOException){}
        disk=DirSize(modeDir);
        if(killReason=="killed-disk")foreach(var junk in Directory.GetFiles(modeDir,"junk*.bin"))File.Delete(junk);   // quota breach: reclaim the space
        var (entries,corrupt)=JournalWriter.Read(Path.Combine(modeDir,"journal.jsonl"));
        WorkerEnvelope? env=null;string outcome;string detail;
        string err;lock(stderr)err=stderr.ToString();
        if(killReason is not null){outcome=killReason;detail=killReason switch{"killed-memory"=>$"memory {peak>>20} MB > {pol.MemoryMb} MB","killed-deadline"=>$"wall {wall:0.0} s > {deadline:0.0} s","killed-disk"=>$"disk > {_lim.DiskQuotaBytes>>20} MB","killed-cpu"=>$"cpu {cpu:0.0} s > {cpuLimit:0.0} s",_=>killReason};}
        else
        {
            var envPath=Path.Combine(modeDir,"envelope.json");
            if(code==0&&File.Exists(envPath))
            {
                try{env=JsonSerializer.Deserialize<WorkerEnvelope>(File.ReadAllBytes(envPath),Json.Options);outcome=env is null?"rejected-envelope":"completed";detail=env is null?"empty envelope":"ok";}
                catch(JsonException ex){outcome="rejected-envelope";detail="unreadable envelope: "+ex.Message;}
            }
            else if(code==0){outcome="exited-without-result";detail="exit code 0 but no envelope";}
            else{outcome=OperatingSystem.IsWindows()&&job is not null&&peak>=memLimit*95/100?"killed-memory":"crashed";detail=$"exit code {code}; "+Tail(err);}
        }
        return (new(mode,outcome,code,p.Id,wall,cpu,peak,disk,beats,entries.Count,corrupt,leftover,detail),env);
    }

    private static long SafeWs(Process p){try{p.Refresh();return p.WorkingSet64;}catch(InvalidOperationException){return 0;}}
    private static string Tail(string s){s=s.Trim();return s.Length<=300?s:"…"+s[^300..];}
    private static long DirSize(string d){try{return Directory.GetFiles(d,"*",SearchOption.AllDirectories).Sum(f=>{try{return new FileInfo(f).Length;}catch(IOException){return 0L;}});}catch(IOException){return 0;}}

    private static void KillTree(Process p,WinJob? job,List<ProcTree.Proc> tree)
    {
        if(OperatingSystem.IsLinux())foreach(var d in ProcTree.Descendants(p.Id))if(!tree.Contains(d))tree.Add(d);   // fresh snapshot before the kill
        job?.Terminate();   // Windows: the job object kills the whole tree at once (no process enumeration needed)
        try{p.Kill(entireProcessTree:job is null);}catch(Exception ex) when(ex is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException){}
        foreach(var t in tree)ProcTree.Kill(t);
    }

    public void Dispose()
    {
        foreach(var c in _active.Values)try{c.Cancel();}catch(ObjectDisposedException){}
        foreach(var p in _live.Values)try{p.Kill(true);}catch(Exception ex) when(ex is InvalidOperationException or System.ComponentModel.Win32Exception){}
        _slots.Dispose();
    }
}
