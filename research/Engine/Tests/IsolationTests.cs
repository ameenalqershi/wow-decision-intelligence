using System.Diagnostics;
using System.Text.Json;
using WowDi.Research.Engine;
using WowDi.Research.Families;
using Xunit;

namespace WowDi.Research.Engine.Tests;

/// <summary>Engine isolation, exercised through the standalone engine's own supervisor and real worker processes (the
/// CLI executable): every family end to end, every injected fault, real cancellation during model build and solve,
/// concurrency without result mixing, supervisor restart with recovery, OS-level freeze (SIGSTOP) and leak checks.</summary>
[Collection("isolation")]   // worker processes are heavy: never run these classes in parallel with each other
public sealed class IsolationTests:IDisposable
{
    private readonly string _store=Path.Combine(Path.GetTempPath(),"wowdi-iso-"+Guid.NewGuid().ToString("N")[..8]);
    private static readonly string Dll=Path.Combine(AppContext.BaseDirectory,"wowdi-engine.dll");
    private static WorkerLauncher Launcher=>WorkerLauncher.ForDll(Dll);
    private static readonly IsolationLimits Fast=new(GraceSeconds:2,HeartbeatTimeoutSeconds:4,DiskQuotaBytes:32L<<20,MaxConcurrentWorkers:2,FallbackBudgetSeconds:2,AllowFaultInjection:true,StallSeconds:2);   // tolerant of a loaded shared host
    private readonly StandaloneEngine _check;
    public IsolationTests(){Directory.CreateDirectory(_store);_check=new StandaloneEngine(Path.Combine(_store,"_check"));}
    public void Dispose(){try{Directory.Delete(_store,true);}catch(IOException){}catch(UnauthorizedAccessException){}}

    private SupervisedDecision Run(Supervisor s,DecisionRequest r,string? fault=null)
    {
        var d=s.Decide(Samples.Bytes(r),fault);
        var v=IsolationStress.Check(_check,_store,r,d);
        Assert.True(v.Count==0,string.Join("; ",v)+" | "+d.Result.Recommendation);
        return d;
    }
    private static bool Good(DecisionResult r)=>r.Verdict is Verdict.ExactFeasible or Verdict.CertifiedGap or Verdict.ProvenOptimal;

    [Fact]
    public void Every_family_runs_in_a_worker_and_is_re_verified_by_the_supervisor()
    {
        using var s=new Supervisor(_store,Launcher,Fast);
        foreach(var fam in Samples.Families)
        {
            var d=Run(s,Samples.Make(fam,"ok-"+fam,7,budget:6));
            Assert.True(Good(d.Result),fam+": "+d.Result.Recommendation);
            Assert.Equal("worker result re-verified",d.Resolution);
            var w=Assert.Single(d.Workers);Assert.Equal("completed",w.Outcome);Assert.True(w.Heartbeats>0);Assert.True(w.PeakMemoryBytes>0);
        }
        Assert.Equal(0,s.LiveWorkers);
    }

    public static TheoryData<string,string> FaultCases=>new()
    {
        // fault, expected outcome of the main worker
        {"crash-start","crashed"},{"exit-silently","exited-without-result"},{"hang-before-solve","killed-stalled|killed-deadline"},{"hang-before-result","killed-stalled|killed-deadline"},
        {"freeze","killed-unresponsive"},{"crash-after-incumbent","crashed"},{"corrupt-journal","crashed"},{"oom-managed","crashed|killed-memory"},
        {"oom-native","killed-memory|crashed"},{"disk-fill","killed-disk"},{"close-pipe","killed-connection-lost|killed-unresponsive"},{"spawn-children","killed-stalled|killed-deadline"},{"fork-bomb","killed-stalled|killed-deadline|crashed"},{"escape","completed"},
        {"forge-objective","completed"},{"forge-bound","completed"},{"forge-plan","completed"},{"wrong-id","completed"},{"garbage-envelope","rejected-envelope"},
    };

    [Theory,MemberData(nameof(FaultCases))]
    public void A_failing_engine_never_takes_down_the_supervisor_and_never_yields_an_unverified_decision(string fault,string expected)
    {
        using var s=new Supervisor(_store,Launcher,Fast);
        var req=Samples.Make("jobshop","f-"+fault,11,budget:6,memoryMb:fault.StartsWith("oom",StringComparison.Ordinal)?300:1024);
        var d=Run(s,req,fault);
        var main=d.Workers[0];
        Assert.Contains(main.Outcome,expected.Split('|'));
        // recovered incumbent or fallback, always re-verified; a process explosion may exhaust the request budget, then the
        // engine abstains (no plan) — never an unverified one
        if(fault!="fork-bomb")Assert.True(Good(d.Result),fault+": "+d.Result.Recommendation);
        else Assert.True(Good(d.Result)||d.Result.Verdict==Verdict.NoSolutionWithinResources&&d.Result.Objective is null,d.Result.Recommendation);
        Assert.Equal(0,main.LeftoverProcesses);
        if(fault=="freeze")Assert.True(main.WallSeconds<4+2,"unresponsive worker must be detected before the deadline");
        if(fault=="corrupt-journal"){Assert.True(main.JournalCorrupt>=2);Assert.Equal("recovered journaled incumbent",d.Resolution);}
        if(fault is "crash-after-incumbent" or "hang-before-result")Assert.Equal("recovered journaled incumbent",d.Resolution);
        if(fault=="disk-fill")Assert.Empty(Directory.GetFiles(Path.Combine(_store,req.RequestId,"main"),"junk*"));
        if(fault.StartsWith("forge",StringComparison.Ordinal)||fault=="wrong-id")Assert.Contains("rejected",d.Result.Recommendation);
        // the supervisor keeps serving after the fault
        Assert.True(Good(Run(s,Samples.Make("flowshop","after-"+fault,3,budget:1)).Result));
        Assert.Equal(0,s.LiveWorkers);
    }

    [Fact]
    public void When_main_and_fallback_both_fail_the_engine_abstains_without_a_plan()
    {
        using var s=new Supervisor(_store,Launcher,Fast);
        var d=Run(s,Samples.Make("roster","both",5,budget:2),"both:crash-start");
        Assert.Equal(Verdict.NoSolutionWithinResources,d.Result.Verdict);Assert.Null(d.Result.Objective);
        Assert.Equal(["crashed","crashed"],d.Workers.Select(w=>w.Outcome));
    }

    [Fact]
    public async Task Cancellation_during_a_real_solve_returns_the_journaled_incumbent()
    {
        using var s=new Supervisor(_store,Launcher,Fast with{AllowFaultInjection=false});
        var js=JobShop.Taillard("ta01",15,15,840612802,398197754);
        var el=JsonSerializer.SerializeToElement(new{jobs=15,machines=15,route=js.Route,duration=js.Dur},Json.Options);
        var req=new DecisionRequest("wowdi.engine.request/1","cancel-solve","jobshop",new(RequiredEvidence.ExactFeasible,60,1,1024),el,Manifests.Synthetic("jobshop",el));
        var journal=Path.Combine(_store,req.RequestId,"main","journal.jsonl");
        var t=Task.Run(()=>s.Decide(Samples.Bytes(req)));
        var sw=Stopwatch.StartNew();
        while(!(File.Exists(journal)&&new FileInfo(journal).Length>0)&&sw.Elapsed.TotalSeconds<30)Thread.Sleep(50);
        Thread.Sleep(1000);   // CP-SAT is now searching
        Assert.True(s.Cancel(req.RequestId));var cancelAt=sw.Elapsed.TotalSeconds;
        var d=await t;
        // the worker's life ends at the kill; the bound covers kill + exit + journal recovery on a loaded CI runner
        Assert.True(sw.Elapsed.TotalSeconds-cancelAt<(OperatingSystem.IsWindows()?15:5),$"cancellation took {sw.Elapsed.TotalSeconds-cancelAt:0.00} s");
        Assert.Equal("cancelled",d.Workers[0].Outcome);Assert.Single(d.Workers);   // no fallback after a cancel
        Assert.Equal(Verdict.ExactFeasible,d.Result.Verdict);Assert.Equal("recovered journaled incumbent",d.Resolution);
        Assert.Empty(IsolationStress.Check(_check,_store,req,d));
    }

    [Fact]
    public async Task Cancellation_during_model_build_stops_the_worker()
    {
        // 1500 employees x 56 days x 3 shifts: the greedy incumbent is journaled, then CP-SAT builds a 252k-literal model;
        // the cancel lands while that model is still being built (well before any CP-SAT incumbent).
        using var s=new Supervisor(_store,Launcher,Fast with{AllowFaultInjection=false});
        var r=Roster.Generate("big",1500,56,3);
        var data=new{employees=r.E,days=r.D,shifts=r.S,need=Enumerable.Range(0,r.D).Select(d=>Enumerable.Range(0,r.S).Select(x=>r.Need[d,x]).ToArray()).ToArray(),
            cost=Enumerable.Range(0,r.E).Select(e=>Enumerable.Range(0,r.D).Select(d=>Enumerable.Range(0,r.S).Select(x=>r.Cost[e,d,x]).ToArray()).ToArray()).ToArray(),
            unavailable=Enumerable.Range(0,r.E).Select(e=>Enumerable.Range(0,r.D).Select(d=>r.Unavailable[e,d]).ToArray()).ToArray(),maxDays=r.MaxDays,shortagePenalty=r.ShortagePenalty};
        var el=JsonSerializer.SerializeToElement(data,Json.Options);
        var req=new DecisionRequest("wowdi.engine.request/1","cancel-build","roster",new(RequiredEvidence.ExactFeasible,120,1,3000),el,Manifests.Synthetic("roster",el));
        var journal=Path.Combine(_store,req.RequestId,"main","journal.jsonl");
        var t=Task.Run(()=>s.Decide(Samples.Bytes(req)));var sw=Stopwatch.StartNew();
        while(!(File.Exists(journal)&&new FileInfo(journal).Length>0)&&sw.Elapsed.TotalSeconds<60)Thread.Sleep(20);
        Thread.Sleep(200);
        Assert.True(s.Cancel(req.RequestId));var cancelAt=sw.Elapsed.TotalSeconds;
        var d=await t;
        Assert.True(sw.Elapsed.TotalSeconds-cancelAt<(OperatingSystem.IsWindows()?15:5),$"cancellation took {sw.Elapsed.TotalSeconds-cancelAt:0.00} s");
        Assert.Equal("cancelled",d.Workers[0].Outcome);Assert.Equal(0,d.Workers[0].LeftoverProcesses);
        var (entries,_)=JournalWriter.Read(journal);
        Assert.Equal("greedy",Assert.Single(entries).Stage);   // nothing from CP-SAT yet: cancelled before/while building
        Assert.Contains("greedy",d.Result.Strategy);
    }

    [Fact]
    public async Task Concurrent_requests_respect_the_worker_limit_and_never_mix_results()
    {
        using var s=new Supervisor(_store,Launcher,Fast);
        int maxLive=0;using var stop=new CancellationTokenSource();
        var probe=Task.Run(()=>{while(!stop.IsCancellationRequested){maxLive=Math.Max(maxLive,s.LiveWorkers);Thread.Sleep(10);}});
        var reqs=Enumerable.Range(0,8).Select(i=>(Req:Samples.Make(Samples.Families[i%6],$"c{i}",100+i,budget:1.5),Fault:i%3==0?"crash-after-incumbent":i%3==1?"forge-objective":null)).ToList();
        var tasks=reqs.Select(x=>s.DecideAsync(Samples.Bytes(x.Req),x.Fault)).ToArray();
        var results=await Task.WhenAll(tasks);stop.Cancel();await probe;
        for(int i=0;i<reqs.Count;i++)Assert.Empty(IsolationStress.Check(_check,_store,reqs[i].Req,results[i]));
        Assert.InRange(maxLive,1,2);
        Assert.Equal(0,s.LiveWorkers);
    }

    [Fact]
    public void A_result_below_the_required_evidence_is_escalated_once_with_a_larger_budget()
    {
        // escalation lives INSIDE the request budget. The main worker returns a verified plan without its bound
        // (test fault 'drop-bound': below the required CertifiedGap), the escalation worker (no fault) supplies the evidence.
        using var s=new Supervisor(_store,Launcher,Fast with{EscalationFactor=2,EscalationMainShare=0.4});
        var req=Samples.Make("flowshop","escalate",3,budget:12,ev:RequiredEvidence.CertifiedGap);
        var sw=Stopwatch.StartNew();var d=Run(s,req,"drop-bound");
        Assert.True(sw.Elapsed.TotalSeconds<=12+2+3,$"request took {sw.Elapsed.TotalSeconds:0.0} s for a 12 s budget + 2 s grace");
        Assert.Equal(["main","escalation"],d.Workers.Select(w=>w.Mode));
        Assert.True(d.Result.Verdict is Verdict.CertifiedGap or Verdict.ProvenOptimal);Assert.StartsWith("escalated",d.Result.Strategy);
        Assert.True(d.Result.MeetsRequiredEvidence);
        // without escalation the same request stays below the required evidence (no hidden extra resources)
        using var s2=new Supervisor(Path.Combine(_store,"noesc"),Launcher,Fast);
        var d2=s2.Decide(Samples.Bytes(req with{RequestId="noesc"}),"drop-bound");
        Assert.Single(d2.Workers);Assert.False(d2.Result.MeetsRequiredEvidence);
    }

    [Fact]
    public async Task A_request_id_cannot_be_reused_or_run_twice()
    {
        using var s=new Supervisor(_store,Launcher,Fast);
        var req=Samples.Make("jobshop","dup",1,budget:2);
        var a=s.DecideAsync(Samples.Bytes(req),"hang-before-result");Thread.Sleep(300);
        var b=s.Decide(Samples.Bytes(req));
        Assert.Equal(Verdict.InputRejected,b.Result.Verdict);Assert.Contains("already running",b.Result.Rejections[0]);
        Assert.True(Good((await a).Result));
        var c=s.Decide(Samples.Bytes(req));
        Assert.Contains("already used",c.Result.Rejections[0]);
    }

    [Fact]
    public void Supervisor_restart_kills_the_orphaned_worker_and_recovers_the_journaled_plan()
    {
        var req=Samples.Make("jobshop","restart",21,budget:60);
        var reqFile=Path.Combine(_store,"restart.json");File.WriteAllBytes(reqFile,Samples.Bytes(req));
        var store=Path.Combine(_store,"s");
        var psi=new ProcessStartInfo(Launcher.FileName){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardInput=true};
        foreach(var a in Launcher.PrefixArgs)psi.ArgumentList.Add(a);
        foreach(var a in new[]{"supervise",store,reqFile,"hang-before-result"})psi.ArgumentList.Add(a);
        using var sup=Process.Start(psi)!;
        var pids=Path.Combine(store,"restart","main","pids.txt");var journal=Path.Combine(store,"restart","main","journal.jsonl");var sw=Stopwatch.StartNew();
        while(!(File.Exists(pids)&&File.Exists(journal)&&JournalWriter.Read(journal).Entries.Count>0)&&sw.Elapsed.TotalSeconds<60)Thread.Sleep(50);
        var first=File.ReadAllLines(pids)[0].Split(' ');
        sup.Kill(entireProcessTree:false);sup.WaitForExit();            // the supervisor dies; its worker is orphaned
        sw.Restart();bool gone=false;
        while(sw.Elapsed.TotalSeconds<10&&!gone)
        {
            if(first[0]=="unit")gone=!LinuxSandbox.Exists(first[1]);    // sandboxed worker: its whole cgroup must disappear
            else try{gone=Process.GetProcessById(int.Parse(first[0])).HasExited;}catch(ArgumentException){gone=true;}
            Thread.Sleep(100);
        }
        Assert.True(gone,"an orphaned worker must stop by itself (stdin EOF / job object)");
        using var s2=new Supervisor(store,Launcher,Fast);
        var rec=Assert.Single(s2.RecoverIncomplete());
        Assert.Equal("restart",rec.RequestId);Assert.Equal(Verdict.ExactFeasible,rec.Verdict);Assert.Contains("supervisor restart",rec.Recommendation);
        var plan=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(store,"restart","decision-plan.json"))).RootElement.Clone();
        var chk=((IRecoverableHandler)_check.Handler("jobshop")!).CheckPlan(req.Data,plan);
        Assert.True(chk.Valid);Assert.Equal(chk.Objective,rec.Objective);
        Assert.Empty(s2.RecoverIncomplete());   // idempotent
    }

    [Fact]
    public void An_OS_frozen_worker_is_detected_by_its_missing_heartbeat()
    {
        if(!OperatingSystem.IsLinux())return;   // SIGSTOP is POSIX; the Windows equivalent is covered by the injected 'freeze'
        using var s=new Supervisor(_store,Launcher,Fast with{AllowFaultInjection=false});
        s.WorkerStarted+=(id,mode,pid)=>{if(mode=="main")Task.Run(()=>{Thread.Sleep(400);Process.Start("kill",["-STOP",pid.ToString(System.Globalization.CultureInfo.InvariantCulture)])!.WaitForExit();});};
        var d=Run(s,Samples.Make("flowshop","sigstop",4,budget:30));
        Assert.Contains(d.Workers[0].Outcome,new[]{"killed-unresponsive","killed-stalled"});Assert.True(d.Workers[0].WallSeconds<10);
        Assert.True(Good(d.Result));
    }

    [Fact]
    public void A_compromised_worker_cannot_reach_the_key_other_requests_the_network_or_other_projects()
    {
        using var s=new Supervisor(_store,Launcher,Fast);
        Run(s,Samples.Make("jobshop","neighbour",3,budget:1));   // another request's evidence in the same store
        var d=Run(s,Samples.Make("jobshop","probe",4,budget:1),"escape");
        var probe=JsonDocument.Parse(File.ReadAllText(Path.Combine(_store,"probe","main","escape.json"))).RootElement;
        if(!s.SandboxActive)return;   // process mode (non-root, Windows): no filesystem/network isolation — documented limitation
        Assert.False(probe.GetProperty("keyReadable").GetBoolean());
        Assert.Equal(0,probe.GetProperty("otherRequestsVisible").GetInt32());
        Assert.False(probe.GetProperty("wroteOutside").GetBoolean());
        Assert.False(probe.GetProperty("otherProjectsVisible").GetBoolean());
        Assert.False(probe.GetProperty("network").GetBoolean());
        Assert.False(File.Exists(Path.Combine(_store,"escape-probe")));
        Assert.True(Good(d.Result));
    }

    [Fact]
    public void The_whole_request_including_fallback_stays_inside_its_budget()
    {
        using var s=new Supervisor(_store,Launcher,Fast);
        foreach(var fault in new[]{"hang-before-result","freeze","both:hang-before-solve","crash-start"})
        {
            var sw=Stopwatch.StartNew();var d=Run(s,Samples.Make("roster","b-"+fault.Replace(":","-"),2,budget:3),fault);
            Assert.True(sw.Elapsed.TotalSeconds<=3+2+2.5,$"{fault}: {sw.Elapsed.TotalSeconds:0.0} s for a 3 s budget + 2 s grace; workers: "+
                string.Join(", ",d.Workers.Select(w=>$"{w.Mode} {w.Outcome} wall {w.WallSeconds:0.00} s leftover {w.LeftoverProcesses}")));
            Assert.Contains("request budget",d.Result.Recommendation+string.Join(";",File.ReadAllText(Path.Combine(_store,"b-"+fault.Replace(":","-"),"worker-report.json"))));
        }
    }

    [Fact]
    public void Evidence_is_signed_and_any_edit_is_detected()
    {
        var keys=Path.Combine(_store,"keys");
        using var s=new Supervisor(Path.Combine(_store,"ev"),Launcher,Fast with{EvidenceKeyDir=keys});
        s.Decide(Samples.Bytes(Samples.Make("flowshop","sig",1,budget:1)));var dir=Path.Combine(_store,"ev","sig");var pub=Path.Combine(keys,"public");
        Assert.Empty(EvidenceSigner.Verify(dir,pub));
        var res=Path.Combine(dir,"result.json");var orig=File.ReadAllText(res);
        // an attacker who edits the result AND recomputes the SHA-256 manifest is still caught by the signature
        File.WriteAllText(res,orig.Replace("\"objective\":","\"objective\": 1+"));
        var sums=string.Join("\n",Directory.GetFiles(dir,"*",SearchOption.AllDirectories).Select(f=>Path.GetRelativePath(dir,f).Replace('\\','/'))
            .Where(r=>r is not ("SHA256SUMS" or "SHA256SUMS.sig")).OrderBy(r=>r,StringComparer.Ordinal)
            .Select(r=>Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Path.Combine(dir,r))))+"  "+r))+"\n";
        File.WriteAllText(Path.Combine(dir,"SHA256SUMS"),sums);
        Assert.Contains(EvidenceSigner.Verify(dir,pub),w=>w.Contains("signature invalid",StringComparison.Ordinal));
        Assert.NotEmpty(EvidenceSigner.Verify(dir,Path.Combine(_store,"no-keys")));   // unknown key: rejected
        File.WriteAllText(res,orig);File.WriteAllText(Path.Combine(dir,"extra.txt"),"planted");
        Assert.Contains(EvidenceSigner.Verify(dir,pub),w=>w.Contains("unlisted file",StringComparison.Ordinal));
    }

    [Fact]
    public void Repeated_mixed_faults_leak_no_processes_handles_or_files()
    {
        int cycles=int.TryParse(Environment.GetEnvironmentVariable("WOWDI_ISOLATION_STRESS"),out var c)?c:12;
        using var s=new Supervisor(_store,Launcher,Fast);
        Run(s,Samples.Make("flowshop","warm",1,budget:1));   // warm-up: lazily opened runtime handles
        GC.Collect();GC.WaitForPendingFinalizers();var fds0=ProcTree.OpenFds();
        var kids0=OperatingSystem.IsLinux()?ProcTree.Descendants(Environment.ProcessId).Count:0;
        var rows=IsolationStress.Run(s,_store,cycles,seed:5,parallel:2).ToList();
        Assert.All(rows,r=>Assert.True(r.Violations.Count==0,r.RequestId+": "+string.Join("; ",r.Violations)));
        Assert.Equal(0,s.LiveWorkers);
        GC.Collect();GC.WaitForPendingFinalizers();
        // small slack for runtime/thread-pool handles (Windows handle counts fluctuate more), never per-request growth
        Assert.InRange(ProcTree.OpenFds(),0,fds0+(OperatingSystem.IsWindows()?64:8));
        if(OperatingSystem.IsLinux())Assert.Equal(kids0,ProcTree.Descendants(Environment.ProcessId).Count);
        Assert.Empty(Directory.GetFiles(_store,"*.tmp",SearchOption.AllDirectories));
    }
}

[CollectionDefinition("isolation",DisableParallelization=true)]
public sealed class IsolationCollection;
