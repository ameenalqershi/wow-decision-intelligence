using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Net.Sockets;
using System.Text.Json;
using WowDi.Research.Families;

namespace WowDi.Research.Engine;

/// <summary>Isolation limits applied to every worker process (the request policy adds budget, cores and memory).</summary>
public sealed record IsolationLimits(
    double GraceSeconds=5,double HeartbeatTimeoutSeconds=3,long DiskQuotaBytes=256L<<20,int MaxConcurrentWorkers=2,
    double FallbackBudgetSeconds=5,double CpuFactor=1.5,bool AllowFaultInjection=false,double PollSeconds=0.05,double EscalationFactor=0,
    double StallSeconds=10,SandboxMode Sandbox=SandboxMode.Auto,int MaxTasks=256,int MaxProcessesWindows=32,double MainShare=0.85,double EscalationMainShare=0.5,
    string? EvidenceKeyDir=null,string? BrokerSocket=null);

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

    private readonly bool _sandbox;private readonly string? _broker;private readonly EvidenceKeyRing _keys;private readonly string _anchor;
    /// <summary>How workers are isolated in this supervisor ("linux-sandbox: ..." or "process: ...").</summary>
    public string IsolationMode{get;}
    public bool SandboxActive=>_sandbox;
    public EvidenceKeyRing Keys=>_keys;public string AnchorPath=>_anchor;public string Store=>_store;

    public Supervisor(string storeRoot,WorkerLauncher launcher,IsolationLimits? limits=null)
    {
        _store=Path.GetFullPath(storeRoot);_launch=launcher;_lim=limits??new();_engine=new StandaloneEngine(_store);
        _slots=new SemaphoreSlim(_lim.MaxConcurrentWorkers);Directory.CreateDirectory(_store);
        _broker=_lim.BrokerSocket is {} bs&&OperatingSystem.IsLinux()?bs:null;
        var (ok,why)=_lim.Sandbox==SandboxMode.Off?(false,"sandbox disabled by configuration"):_broker is not null?(true,"broker"):LinuxSandbox.Availability;
        if(_lim.Sandbox==SandboxMode.Required&&!ok)throw new InvalidOperationException("worker sandbox required but unavailable: "+why);
        _sandbox=ok;
        IsolationMode=_broker is not null?"broker-sandbox: unprivileged supervisor; workers started by the isolation broker as the caller's uid, cgroup v2 limits, no network, no capabilities, private filesystem view"
            :ok?"linux-sandbox: transient systemd service, cgroup v2 MemoryMax/TasksMax/CPUQuota, no network, no capabilities, private filesystem view"
            :OperatingSystem.IsWindows()?"process: Windows Job Object (memory, process count, kill-on-close)":"process: RSS/CPU polling and process-tree kill ("+why+")";
        _keys=new EvidenceKeyRing(_lim.EvidenceKeyDir);
        // the anchor lives with the keys (outside the store): a store replaced by an older copy no longer matches it
        _anchor=Path.Combine(_keys.Dir,"anchor-"+Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(_store)))[..12]+".json");
    }

    public int LiveWorkers=>_live.Count;
    public bool Cancel(string requestId){if(!_active.TryGetValue(requestId,out var c))return false;c.Cancel();return true;}

    public SupervisedDecision Decide(byte[] request,string? fault=null,CancellationToken ct=default)=>DecideAsync(request,fault,ct).GetAwaiter().GetResult();

    public async Task<SupervisedDecision> DecideAsync(byte[] request,string? fault=null,CancellationToken ct=default)
    {
        var pre=_engine.Precheck(request,out var req);
        if(pre is not null)return new(pre,[],"precheck");
        var dir=Path.Combine(_store,req!.RequestId);
        if(req.Policy.RequireIsolation&&!_sandbox)   // strict mode: never a silent downgrade to an unisolated worker
            return new(Refuse(req,"the request requires worker isolation, which is not available here ("+IsolationMode+")"),[],"isolation-required");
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
            // ONE budget per request (policy budget + one grace), shared by main, escalation and fallback workers: no stage
            // may extend it; a follow-up worker only gets what is left (minus a 1 s start/verify reserve) or is skipped.
            var clock=Stopwatch.StartNew();double B=req.Policy.BudgetSeconds,G=_lim.GraceSeconds;
            double Remaining()=>B+G-clock.Elapsed.TotalSeconds;
            bool escalation=_lim.EscalationFactor>1;
            try
            {
                var mainFault=fault is {} mf&&mf.StartsWith("both:",StringComparison.Ordinal)?mf[5..]:fault;
                var mainBudget=B*(escalation?_lim.EscalationMainShare:_lim.MainShare);
                State(dir,"main-running",reports,0);
                var (rep,env)=await RunWorker(dir,req,"main",mainBudget,Math.Min(mainBudget+G,Remaining()),mainFault,cts.Token);reports.Add(rep);
                (final,var why)=Accept(req,h,rep,env);State(dir,"main-finished",reports,clock.Elapsed.TotalSeconds);
                if(final is not null)
                {
                    times=env!.Times;resolution="worker result re-verified";
                    // escalation: a verified result below the requested evidence gets one more worker with the REST of the budget
                    if(escalation&&!cts.IsCancellationRequested&&Rank(final)<(int)req.Policy.RequiredEvidence&&final.Found&&final.ExactValid)
                    {
                        var rem=Remaining();
                        if(rem-1.0<0.3)notes.Add($"escalation skipped: {Math.Max(0,rem):0.0} s of the request budget left");
                        else
                        {
                            var (erep,eenv)=await RunWorker(dir,req,"escalation",rem-1.0,rem,null,cts.Token);reports.Add(erep);
                            var (efinal,ewhy)=Accept(req,h,erep,eenv);
                            if(efinal is {Found:true,ExactValid:true}&&(Rank(efinal)>Rank(final)||Rank(efinal)==Rank(final)&&efinal.Objective<final.Objective))
                            {final=efinal with{Strategy="escalated: "+efinal.Strategy};times=eenv!.Times;resolution="escalated worker result re-verified";}
                            else notes.Add($"escalation worker: {erep.Outcome}{(ewhy is null?"":" ("+ewhy+")")}; evidence not improved");
                        }
                    }
                }
                else
                {
                    notes.Add($"main worker: {rep.Outcome}{(why is null?"":" ("+why+")")}");
                    if(Recover(req,h,dir,"main") is {} rec){final=rec;resolution="recovered journaled incumbent";}
                    else if(cts.IsCancellationRequested){resolution="cancelled";}
                    else if(Remaining()-1.0<0.3){resolution="no budget left for a fallback";notes.Add($"fallback skipped: {Math.Max(0,Remaining()):0.0} s of the request budget left");}
                    else
                    {
                        var fbFault=fault is {} f&&f.StartsWith("both:",StringComparison.Ordinal)?f[5..]:null;
                        var rem=Remaining();
                        var (frep,fenv)=await RunWorker(dir,req,"fallback",Math.Min(_lim.FallbackBudgetSeconds,rem-1.0),rem,fbFault,cts.Token);reports.Add(frep);
                        (final,why)=Accept(req,h,frep,fenv);
                        if(final is not null){times=fenv!.Times;final=final with{Strategy="fallback: "+final.Strategy};resolution="fallback worker result re-verified";}
                        else
                        {
                            notes.Add($"fallback worker: {frep.Outcome}{(why is null?"":" ("+why+")")}");
                            final=Recover(req,h,dir,"fallback");resolution=final is null?"no verified plan":"recovered journaled fallback incumbent";
                        }
                    }
                }
                State(dir,"verifying",reports,clock.Elapsed.TotalSeconds);
                notes.Add($"request budget {B:0.###} s + grace {G:0.###} s, used {clock.Elapsed.TotalSeconds:0.00} s by {reports.Count} worker(s); isolation {(_sandbox?"linux-sandbox":"process")}");
            }
            finally{_slots.Release();}
            final??=new(true,[],false,null,false,false,0,null,null,null,null,cts.IsCancellationRequested?"cancelled; no verified incumbent had been journaled":"every worker failed and no verified incumbent was journaled");
            return Done(req,dir,final,times,reports,notes,resolution);
        }
        finally{_active.TryRemove(req.RequestId,out _);}
    }

    private SupervisedDecision Done(DecisionRequest req,string dir,FamilyRun run,StageTimes times,List<WorkerReport> reports,List<string> notes,string resolution)
    {
        State(dir,"finished",reports,reports.Sum(r=>r.WallSeconds));
        File.WriteAllText(Path.Combine(dir,"worker-report.json"),JsonSerializer.Serialize(new{resolution,notes,workers=reports},Json.Options));
        // the exact plan the verdict refers to (re-verified by the supervisor): lets anyone re-check the decision later
        if(run.Found&&run.ExactValid&&run.Candidate is {} cand)File.WriteAllText(Path.Combine(dir,"decision-plan.json"),JsonSerializer.Serialize(cand,Json.Options));
        var artifacts=Directory.GetFiles(dir,"*",SearchOption.AllDirectories).Select(f=>Path.GetRelativePath(dir,f).Replace('\\','/')).Where(f=>f!="SHA256SUMS").OrderBy(f=>f,StringComparer.Ordinal).ToList();
        var note=notes.Count==0?null:"Isolation: "+string.Join("; ",notes)+$". Resolution: {resolution}.";
        var res=StandaloneEngine.Finish(req,run,times,artifacts,dir,note);
        EvidenceSigner.Sign(dir,_keys);   // ECDSA over the manifest, key invisible to sandboxed workers
        EvidenceLog.Append(_store,_keys,_anchor,req.RequestId,Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Path.Combine(dir,"SHA256SUMS")))));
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

    /// <summary>Best journaled incumbent and best journaled bound that pass the supervisor's own checks. Only durable
    /// entries (a torn last line was never completely written) of THIS model (same fingerprint) are considered; plan claims
    /// only order the candidates; every bound certificate is re-checked independently and must not exceed the plan.</summary>
    private static FamilyRun? Recover(DecisionRequest req,IRecoverableHandler h,string dir,string mode)
    {
        var jr=JournalWriter.ReadDetailed(Path.Combine(dir,mode,"journal.jsonl"));var fp=Fingerprint.Of(req);
        var mine=jr.Entries.Where(e=>e.Fingerprint==fp).ToList();int foreign=jr.Entries.Count-mine.Count;
        (JournalEntry E,PlanCheck C)? best=null;int rejected=0;
        foreach(var e in mine.Where(e=>e.Kind=="plan").OrderBy(e=>e.Claimed).ThenByDescending(e=>e.Seq).Take(64))
        {
            var c=h.CheckPlan(req.Data,e.Plan);
            if(!c.Valid){rejected++;continue;}
            if(best is null||c.Objective<best.Value.C.Objective)best=(e,c);
        }
        if(best is not {} b)return null;
        long? bound=null;string? method=null;int boundsRejected=0;
        foreach(var e in mine.Where(e=>e.Kind=="bound").OrderByDescending(e=>e.Claimed).Take(16))
        {
            JsonElement? cert=e.Plan.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined?null:e.Plan;
            if(e.Claimed<=b.C.Objective&&h.CheckBound(req.Data,e.Stage,e.Claimed,cert)){bound=e.Claimed;method="recovered and independently re-checked: "+e.Stage;break;}
            boundsRejected++;
        }
        return new(true,[],false,$"recovered incumbent ({b.E.Stage})",true,true,b.C.Objective,bound,method,null,null,
            $"recovered from the {mode} worker's journal (entry {b.E.Seq}; {jr.Entries.Count} durable, {jr.Corrupt} corrupt, torn tail: {(jr.TornTail?"yes":"no")}, " +
            $"{foreign} of another model ignored, {rejected} plans and {boundsRejected} bounds failed re-verification); "+(bound is null?"no certified bound":"certified bound re-checked"))
            {Candidate=b.E.Plan};
    }

    /// <summary>Request state for restarts and audits (stage, workers, time used).</summary>
    private static void State(string dir,string stage,List<WorkerReport> reports,double used)
    {
        try{File.WriteAllText(Path.Combine(dir,"state.json"),JsonSerializer.Serialize(new{stage,updated=DateTimeOffset.UtcNow,usedSeconds=Math.Round(used,2),
            workers=reports.Select(r=>new{r.Mode,r.Outcome,r.WallSeconds,r.CpuSeconds,r.PeakMemoryBytes})},Json.Options));}
        catch(IOException){}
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
            var last=File.Exists(Path.Combine(dir,"state.json"))?JsonDocument.Parse(File.ReadAllText(Path.Combine(dir,"state.json"))).RootElement.GetProperty("stage").GetString():"unknown";
            done.Add(Done(req,dir,run,new(0,0,0,0,0,0,0),[],[$"supervisor restart: request found incomplete at stage '{last}', {killed} surviving worker process(es) killed"],"recovered after supervisor restart").Result);
        }
        return done;
    }

    private static int KillRecorded(string modeDir)
    {
        var f=Path.Combine(modeDir,"pids.txt");if(!File.Exists(f))return 0;int n=0;
        foreach(var line in File.ReadAllLines(f))
        {
            var p=line.Split(' ');
            if(p.Length==2&&p[0]=="unit"){if(LinuxSandbox.Exists(p[1])){LinuxSandbox.Kill(p[1]);n++;}continue;}   // broker mode: the broker's RuntimeMaxSec bounds orphans
            if(p.Length!=2||!int.TryParse(p[0],out var pid)||!long.TryParse(p[1],out var start))continue;
            if(OperatingSystem.IsLinux()){var pr=new ProcTree.Proc(pid,0,start);if(ProcTree.Alive(pr)){ProcTree.Kill(pr);n++;}}
            else try{var q=Process.GetProcessById(pid);if(q.StartTime.ToUniversalTime().Ticks==start){q.Kill(true);n++;}}catch(Exception ex) when(ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception){}
        }
        return n;
    }

    // ------------------------------------------------------------------------------------------ one worker process

    private async Task<(WorkerReport,WorkerEnvelope?)> RunWorker(string dir,DecisionRequest req,string mode,double budget,double deadline,string? fault,CancellationToken ct)
    {
        if(_broker is not null&&OperatingSystem.IsLinux())return await RunWorkerBroker(dir,req,mode,budget,deadline,fault,ct);
        var modeDir=Path.Combine(dir,mode);Directory.CreateDirectory(modeDir);
        File.WriteAllText(Path.Combine(modeDir,"job.json"),JsonSerializer.Serialize(new WorkerJob(req.RequestId,req.Family,mode,budget,fault),Json.Options));
        var pol=req.Policy;long memLimit=(long)pol.MemoryMb<<20;
        var env=new Dictionary<string,string>
        {
            ["DOTNET_GCHeapHardLimit"]=Math.Max(64L<<20,memLimit*6/10).ToString("X",CultureInfo.InvariantCulture),   // managed share
            ["DOTNET_PROCESSOR_COUNT"]=pol.Cores.ToString(CultureInfo.InvariantCulture),["DOTNET_gcServer"]="0",["DOTNET_DbgEnableMiniDump"]="0",
            ["DOTNET_EnableDiagnostics"]="0",["DOTNET_NOLOGO"]="1",
        };
        if(_lim.AllowFaultInjection)env[EngineWorker.FaultSwitch]="1";
        var args=_launch.PrefixArgs.Concat(["worker",dir,mode]).ToList();
        string? unit=null;ProcessStartInfo psi;
        if(_sandbox)
        {
            unit=LinuxSandbox.NewUnit(req.RequestId,mode);
            env["HOME"]=dir;env["TMPDIR"]=modeDir;
            if(Environment.GetEnvironmentVariable("DOTNET_ROOT") is {Length:>0} dr)env["DOTNET_ROOT"]=dr;
            var ro=new List<string>{Path.GetDirectoryName(Path.GetFullPath(_launch.FileName))!};
            ro.AddRange(_launch.PrefixArgs.Where(File.Exists).Select(f=>Path.GetDirectoryName(Path.GetFullPath(f))!));
            if(env.TryGetValue("DOTNET_ROOT",out var root))ro.Add(root);
            psi=LinuxSandbox.Wrap(unit,_launch.FileName,args,env,dir,pol.MemoryMb,pol.Cores,_lim.MaxTasks,deadline+10,ro);
        }
        else
        {
            psi=new ProcessStartInfo(_launch.FileName){UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true};
            foreach(var a in args)psi.ArgumentList.Add(a);
            foreach(var (k,v) in env)psi.Environment[k]=v;
            if(!_lim.AllowFaultInjection)psi.Environment.Remove(EngineWorker.FaultSwitch);
        }

        var sw=Stopwatch.StartNew();Process p;WinJob? job=null;
        try{p=Process.Start(psi)!;}
        catch(Exception ex) when(ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {return (new(mode,"start-failed",null,0,0,0,0,0,0,0,0,0,ex.Message),null);}
        using var _p=p;_live[p.Id]=p;
        long start=0;
        try
        {
            if(OperatingSystem.IsWindows()){job=new WinJob(memLimit,_lim.MaxProcessesWindows);job.Assign(p);}
            if(!_sandbox)try{p.PriorityClass=ProcessPriorityClass.BelowNormal;}catch(Exception ex) when(ex is System.ComponentModel.Win32Exception or InvalidOperationException){}
            start=OperatingSystem.IsLinux()?ProcTree.Stat(p.Id)?.Start??0:p.StartTime.ToUniversalTime().Ticks;
            File.WriteAllText(Path.Combine(modeDir,"pids.txt"),unit is null?$"{p.Id} {start}\n":$"unit {unit}\n");
        }
        catch(Exception ex) when(ex is System.ComponentModel.Win32Exception or InvalidOperationException){}
        if(unit is null)WorkerStarted?.Invoke(req.RequestId,mode,p.Id);
        else _=Task.Run(async()=>{for(int i=0;i<100;i++){var pr=LinuxSandbox.Procs(unit);if(pr.Length>0){WorkerStarted?.Invoke(req.RequestId,mode,pr[0]);return;}await Task.Delay(30);}});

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
        double cpuLimit=Math.Max(1,pol.Cores)*deadline*_lim.CpuFactor+2;
        // stall: heartbeats keep coming but the computation uses no CPU (deadlock, endless wait): measured as CPU progress
        double stallCpu=-1;var stallClock=Stopwatch.StartNew();
        while(!p.HasExited)
        {
            try{await Task.Delay(TimeSpan.FromSeconds(_lim.PollSeconds),ct);}catch(OperationCanceledException){killReason??="cancelled";}
            if(p.HasExited)break;
            if(killReason is null)
            {
                long mem;
                if(unit is not null){mem=LinuxSandbox.MemoryCurrent(unit);peak=Math.Max(peak,LinuxSandbox.MemoryPeak(unit));cpu=LinuxSandbox.CpuSeconds(unit);}
                else
                {
                    if(OperatingSystem.IsLinux()&&lastTree.Elapsed.TotalSeconds>=0.5)
                    {
                        lastTree.Restart();var desc=ProcTree.Descendants(p.Id);
                        foreach(var d in desc)if(!tree.Contains(d))tree.Add(d);
                        try{File.WriteAllLines(Path.Combine(modeDir,"pids.txt"),new[]{$"{p.Id} {start}"}.Concat(tree.Select(t=>$"{t.Pid} {t.Start}")));}catch(IOException){}
                    }
                    mem=OperatingSystem.IsLinux()?ProcTree.RssBytes(p.Id)+tree.Where(ProcTree.Alive).Sum(t=>ProcTree.RssBytes(t.Pid)):SafeWs(p);
                    try{cpu=p.TotalProcessorTime.TotalSeconds;}catch(InvalidOperationException){}
                }
                peak=Math.Max(peak,mem);
                if(stallCpu<0||cpu-stallCpu>=0.05*Math.Max(1,_lim.StallSeconds/2)){stallCpu=cpu;stallClock.Restart();}
                if(lastDisk.Elapsed.TotalSeconds>=0.25){lastDisk.Restart();disk=DirSize(modeDir);}
                if(ct.IsCancellationRequested)killReason="cancelled";
                else if(sw.Elapsed.TotalSeconds>deadline)killReason="killed-deadline";
                else if(unit is null&&mem>memLimit)killReason="killed-memory";          // sandbox: the kernel enforces MemoryMax
                else if(disk>_lim.DiskQuotaBytes)killReason="killed-disk";
                else if(cpu>cpuLimit)killReason="killed-cpu";
                else if(eof&&!doneLine&&eofAt.Elapsed.TotalSeconds>1)killReason="killed-connection-lost";
                else if(!doneLine&&lastBeat.Elapsed.TotalSeconds>_lim.HeartbeatTimeoutSeconds)killReason="killed-unresponsive";
                else if(!doneLine&&beats>0&&lastBeat.Elapsed.TotalSeconds<0.5*_lim.HeartbeatTimeoutSeconds&&stallClock.Elapsed.TotalSeconds>_lim.StallSeconds
                    &&lastBeat.Elapsed.TotalSeconds<stallClock.Elapsed.TotalSeconds-0.5*_lim.StallSeconds)killReason="killed-stalled";   // alive DURING the stall, not merely before it   // heartbeat alive, computation not
            }
            if(killReason is not null){KillTree(p,job,tree,unit);break;}
        }
        try{await p.WaitForExitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));}catch(TimeoutException){KillTree(p,job,tree,unit);}
        await Task.WhenAny(Task.WhenAll(outTask,errTask),Task.Delay(2000));
        var wall=sw.Elapsed.TotalSeconds;int? code=p.HasExited?p.ExitCode:null;
        if(OperatingSystem.IsWindows()&&job is not null)peak=Math.Max(peak,job.PeakMemory);
        string err;lock(stderr)err=stderr.ToString();
        if(unit is not null)
        {   // systemd's own account of the service (cgroup totals of the whole worker tree)
            if(ParseSize(err,"Memory peak:") is {} mp)peak=Math.Max(peak,mp);
            if(ParseSeconds(err,"CPU time consumed:") is {} cs)cpu=Math.Max(cpu,cs);
        }
        // leftovers: the unit's cgroup must be empty (sandbox), every process ever seen in the tree gone (Linux), or the job empty (Windows)
        await Task.Delay(100);
        int Left()=>unit is not null?LinuxSandbox.Procs(unit).Length:OperatingSystem.IsLinux()?tree.Count(ProcTree.Alive):job is not null?Math.Max(0,job.ActiveProcesses):0;
        int leftover=Left();
        if(leftover>0){KillTree(p,job,tree,unit);await Task.Delay(200);leftover=Left();}
        job?.Dispose();_live.TryRemove(p.Id,out _);
        foreach(var tmp in Directory.GetFiles(modeDir,"*.tmp"))try{File.Delete(tmp);}catch(IOException){}
        disk=DirSize(modeDir);
        if(killReason=="killed-disk")foreach(var junk in Directory.GetFiles(modeDir,"junk*.bin"))File.Delete(junk);   // quota breach: reclaim the space
        var (entries,corrupt)=JournalWriter.Read(Path.Combine(modeDir,"journal.jsonl"));
        WorkerEnvelope? envl=null;string outcome;string detail;
        bool oom=err.Contains("Finished with result: oom-kill",StringComparison.Ordinal);
        if(killReason is not null){outcome=killReason;detail=killReason switch{"killed-memory"=>$"memory {peak>>20} MB > {pol.MemoryMb} MB","killed-deadline"=>$"wall {wall:0.0} s > {deadline:0.0} s","killed-disk"=>$"disk > {_lim.DiskQuotaBytes>>20} MB","killed-cpu"=>$"cpu {cpu:0.0} s > {cpuLimit:0.0} s","killed-stalled"=>$"heartbeat alive but no CPU progress for {_lim.StallSeconds:0.#} s",_=>killReason};}
        else
        {
            var envPath=Path.Combine(modeDir,"envelope.json");
            if(code==0&&File.Exists(envPath))
            {
                try{envl=JsonSerializer.Deserialize<WorkerEnvelope>(File.ReadAllBytes(envPath),Json.Options);outcome=envl is null?"rejected-envelope":"completed";detail=envl is null?"empty envelope":"ok";}
                catch(JsonException ex){outcome="rejected-envelope";detail="unreadable envelope: "+ex.Message;}
            }
            else if(code==0){outcome="exited-without-result";detail="exit code 0 but no envelope";}
            else if(oom){outcome="killed-memory";detail=$"cgroup MemoryMax {pol.MemoryMb} MB reached: killed by the kernel (peak {peak>>20} MB)";}
            else{outcome=OperatingSystem.IsWindows()&&job is not null&&peak>=memLimit*95/100?"killed-memory":"crashed";detail=$"exit code {code}; "+Tail(err);}
        }
        return (new(mode,outcome,code,p.Id,wall,cpu,peak,disk,beats,entries.Count,corrupt,leftover,detail),envl);
    }

    /// <summary>Broker mode: the worker is started, inspected, killed and reaped by the isolation broker; heartbeats come
    /// through a file in the worker's directory; the supervisor needs no privileges.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("linux")]
    private async Task<(WorkerReport,WorkerEnvelope?)> RunWorkerBroker(string dir,DecisionRequest req,string mode,double budget,double deadline,string? fault,CancellationToken ct)
    {
        var modeDir=Path.Combine(dir,mode);Directory.CreateDirectory(modeDir);var hbPath=Path.Combine(modeDir,"heartbeat");
        File.WriteAllText(Path.Combine(modeDir,"job.json"),JsonSerializer.Serialize(new WorkerJob(req.RequestId,req.Family,mode,budget,fault),Json.Options));
        var pol=req.Policy;var sw=Stopwatch.StartNew();
        IsolationBroker.Response Call(IsolationBroker.Request q){try{return IsolationBroker.Call(_broker!,q);}catch(Exception ex) when(ex is SocketException or IOException){return new(false,"broker unreachable: "+ex.Message);}}
        var l=Call(new("launch",dir,mode,budget,deadline,pol.MemoryMb,pol.Cores,_lim.AllowFaultInjection&&fault is not null));
        if(!l.Ok)return (new(mode,"start-failed",null,0,0,0,0,0,0,0,0,0,"broker refused: "+l.Error),null);
        var unit=l.Unit!;File.WriteAllText(Path.Combine(modeDir,"pids.txt"),$"unit {unit}\n");
        _=Task.Run(async()=>{for(int i=0;i<100;i++){var pr=LinuxSandbox.Procs(unit);if(pr.Length>0){WorkerStarted?.Invoke(req.RequestId,mode,pr[0]);return;}await Task.Delay(30);}});
        string? kill=null;string lastHb="";var lastBeat=Stopwatch.StartNew();var lastStatus=Stopwatch.StartNew();bool done=false;int beats=0;long peak=0,disk=0;double cpu=0,stallCpu=-1;var stallClock=Stopwatch.StartNew();
        IsolationBroker.Response st=new(true);double cpuLimit=Math.Max(1,pol.Cores)*deadline*_lim.CpuFactor+2;
        while(true)
        {
            try{await Task.Delay(TimeSpan.FromSeconds(_lim.PollSeconds),ct);}catch(OperationCanceledException){kill??="cancelled";}
            try{var hb=File.Exists(hbPath)?File.ReadAllText(hbPath):"";if(hb!=lastHb){lastHb=hb;lastBeat.Restart();beats++;if(hb.StartsWith("DONE",StringComparison.Ordinal))done=true;}}catch(IOException){}
            if(lastStatus.Elapsed.TotalSeconds>=0.25||done){lastStatus.Restart();st=Call(new("status",Unit:unit));if(st.Ok){peak=Math.Max(peak,st.MemoryPeak);cpu=Math.Max(cpu,st.CpuSeconds);}disk=DirSize(modeDir);}
            if(st.Ok&&st.State is "inactive" or "failed")break;
            if(kill is null)
            {
                if(stallCpu<0||cpu-stallCpu>=0.05*Math.Max(1,_lim.StallSeconds/2)){stallCpu=cpu;stallClock.Restart();}
                if(ct.IsCancellationRequested)kill="cancelled";
                else if(sw.Elapsed.TotalSeconds>deadline)kill="killed-deadline";
                else if(disk>_lim.DiskQuotaBytes)kill="killed-disk";
                else if(cpu>cpuLimit)kill="killed-cpu";
                else if(!done&&lastBeat.Elapsed.TotalSeconds>_lim.HeartbeatTimeoutSeconds+(beats==0?3:0))kill="killed-unresponsive";
                else if(!done&&beats>1&&lastBeat.Elapsed.TotalSeconds<0.5*_lim.HeartbeatTimeoutSeconds&&stallClock.Elapsed.TotalSeconds>_lim.StallSeconds
                    &&lastBeat.Elapsed.TotalSeconds<stallClock.Elapsed.TotalSeconds-0.5*_lim.StallSeconds)kill="killed-stalled";   // alive DURING the stall, not merely before it
            }
            if(kill is not null){Call(new("kill",Unit:unit));await Task.Delay(200);st=Call(new("status",Unit:unit));break;}
        }
        var fin=Call(new("status",Unit:unit));if(fin.Ok)st=fin;
        int leftover=st.Procs;Call(new("reap",Unit:unit));
        var wall=sw.Elapsed.TotalSeconds;
        foreach(var tmp in Directory.GetFiles(modeDir,"*.tmp"))try{File.Delete(tmp);}catch(IOException){}
        if(kill=="killed-disk")foreach(var junk in Directory.GetFiles(modeDir,"junk*.bin"))File.Delete(junk);
        disk=DirSize(modeDir);
        var (entries,corrupt)=JournalWriter.Read(Path.Combine(modeDir,"journal.jsonl"));
        WorkerEnvelope? envl=null;string outcome,detail;var envPath=Path.Combine(modeDir,"envelope.json");
        if(kill is not null){outcome=kill;detail=kill;}
        else if(st.Result=="oom-kill"){outcome="killed-memory";detail=$"cgroup MemoryMax {pol.MemoryMb} MB reached: killed by the kernel";}
        else if(st.ExitStatus==0&&File.Exists(envPath))
        {
            try{envl=JsonSerializer.Deserialize<WorkerEnvelope>(File.ReadAllBytes(envPath),Json.Options);outcome=envl is null?"rejected-envelope":"completed";detail=envl is null?"empty envelope":"ok";}
            catch(JsonException ex){outcome="rejected-envelope";detail="unreadable envelope: "+ex.Message;}
        }
        else if(st.ExitStatus==0){outcome="exited-without-result";detail="exit code 0 but no envelope";}
        else{outcome="crashed";detail=$"service result {st.Result}, exit status {st.ExitStatus}";}
        return (new(mode,outcome,st.ExitStatus,0,wall,cpu,peak,disk,beats,entries.Count,corrupt,leftover,detail),envl);
    }

    static long? ParseSize(string text,string label)
    {
        var i=text.LastIndexOf(label,StringComparison.Ordinal);if(i<0)return null;
        var tok=text[(i+label.Length)..].TrimStart().Split(' ','\n','(')[0];if(tok.Length<2)return null;
        double mul=tok[^1] switch{'K'=>1<<10,'M'=>1<<20,'G'=>1<<30,'B'=>1,_=>0};
        return mul>0&&double.TryParse(tok[..^1],NumberStyles.Float,CultureInfo.InvariantCulture,out var v)?(long)(v*mul):null;
    }
    static double? ParseSeconds(string text,string label)
    {
        var i=text.LastIndexOf(label,StringComparison.Ordinal);if(i<0)return null;
        var tok=text[(i+label.Length)..].TrimStart().Split('\n')[0].Trim();double total=0;
        foreach(var part in tok.Split(' ',StringSplitOptions.RemoveEmptyEntries))
        {
            var num=new string(part.TakeWhile(c=>char.IsDigit(c)||c=='.').ToArray());var unitS=part[num.Length..];
            if(!double.TryParse(num,NumberStyles.Float,CultureInfo.InvariantCulture,out var v))return null;
            total+=unitS switch{"ms"=>v/1000,"s"=>v,"min"=>v*60,"h"=>v*3600,"us"=>v/1e6,_=>0};
        }
        return total;
    }

    private static long SafeWs(Process p){try{p.Refresh();return p.WorkingSet64;}catch(InvalidOperationException){return 0;}}
    private static string Tail(string s){s=s.Trim();return s.Length<=300?s:"…"+s[^300..];}
    private static long DirSize(string d){try{return Directory.GetFiles(d,"*",SearchOption.AllDirectories).Sum(f=>{try{return new FileInfo(f).Length;}catch(IOException){return 0L;}});}catch(IOException){return 0;}}

    private static void KillTree(Process p,WinJob? job,List<ProcTree.Proc> tree,string? unit=null)
    {
        if(unit is not null)LinuxSandbox.Kill(unit);   // the whole cgroup, whatever the worker spawned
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
