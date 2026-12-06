using System.Text.Json;
using WowDi.Research.Decomposition;
using WowDi.Research.Engine;
using WowDi.Research.Families;

// wowdi-engine run <request.json> [store]   |   wowdi-engine selftest <store> [solomonFile]
var store=args.Length>2?args[2]:Path.Combine(Path.GetTempPath(),"wowdi-engine-runs");
switch(args.ElementAtOrDefault(0))
{
    case "worker":   // internal: one isolated engine run (started by the supervisor)
        return EngineWorker.Main(args[1],args[2]);
    case "supervise":   // supervise <store> <request.json> [fault]: one request through an isolated worker
    {
        var broker=Environment.GetEnvironmentVariable("WOWDI_BROKER_SOCKET");
        using var sup=new Supervisor(args[1],WorkerLauncher.Self(typeof(SelfTest).Assembly.Location),new IsolationLimits(AllowFaultInjection:args.Length>3,BrokerSocket:broker,
            EvidenceKeyDir:Environment.GetEnvironmentVariable("WOWDI_EVIDENCE_KEYS")));
        var d=sup.Decide(File.ReadAllBytes(args[2]),args.ElementAtOrDefault(3));
        uint? uid=OperatingSystem.IsLinux()?File.ReadAllLines("/proc/self/status").Where(l=>l.StartsWith("Uid:",StringComparison.Ordinal)).Select(l=>uint.Parse(l.Split('\t',StringSplitOptions.RemoveEmptyEntries)[1])).FirstOrDefault():null;
        Console.WriteLine(JsonSerializer.Serialize(new{d.Result,d.Workers,d.Resolution,supervisorUid=uid,isolation=sup.IsolationMode},Json.Options));return d.Result.Verdict is Verdict.Invalid?3:0;
    }
    case "stress":   // stress <store> <cycles> <seed> [parallel]: mixed fault injection through the supervisor
    {
        int cycles=int.Parse(args[2]),seed=int.Parse(args[3]),par=args.Length>4?int.Parse(args[4]):2;
        using var sup=new Supervisor(args[1],WorkerLauncher.Self(typeof(SelfTest).Assembly.Location),new IsolationLimits(GraceSeconds:2,HeartbeatTimeoutSeconds:2,DiskQuotaBytes:32L<<20,MaxConcurrentWorkers:par,FallbackBudgetSeconds:2,AllowFaultInjection:true));
        int bad=0,n=0;var fd0=ProcTree.OpenFds();
        foreach(var row in IsolationStress.Run(sup,args[1],cycles,seed,par)){n++;if(row.Violations.Count>0)bad++;Console.WriteLine("ROW "+JsonSerializer.Serialize(row,Json.Options).Replace("\n","").Replace("\r",""));}
        GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();
        var kinds=OperatingSystem.IsLinux()?string.Join(",",Directory.GetFiles("/proc/self/fd").Select(f=>{try{var t=File.ResolveLinkTarget(f,false)?.ToString()??"?";return t.Split(':')[0].Split('/').Take(3).Aggregate((a,b)=>a+"/"+b);}catch(IOException){return "?";}}).GroupBy(x=>x).Select(g=>g.Key+"="+g.Count())):"";
        Console.WriteLine($"STRESS {n} requests, {bad} with invariant violations, live workers {sup.LiveWorkers}, fds {fd0}->{ProcTree.OpenFds()} after GC [{kinds}], os {System.Runtime.InteropServices.RuntimeInformation.OSDescription}, isolation {sup.IsolationMode}");
        return bad==0&&sup.LiveWorkers==0?0:1;
    }
    case "horizon":   // horizon <products> <weeks> <seed> <secondsPerWeek> [policy,policy,...]: rolling-horizon / stability study
    {
        var names=args.Length>5?args[5].Split(','):null;
        var pols=names is null?Horizon.Policies:Horizon.Policies.Where(p=>names.Contains(p.Name)).ToArray();
        foreach(var pol in pols)
        {
            var run=Horizon.Study(int.Parse(args[1]),int.Parse(args[2]),int.Parse(args[3]),double.Parse(args[4],System.Globalization.CultureInfo.InvariantCulture),[pol])[0];
            Console.WriteLine("RUN "+JsonSerializer.Serialize(run with{Trace=[]},Json.Options).Replace("\n","").Replace("\r",""));
            Console.WriteLine("TRACE "+JsonSerializer.Serialize(new{run.Policy,run.Seed,run.Trace}));
        }
        return 0;
    }
    case "finance-sweep":   // finance-sweep <count> <firstSeed>: liquidity invariants on synthetic financial scenarios
    {
        var engine=new StandaloneEngine(Path.Combine(Path.GetTempPath(),"wowdi-fin"));int n=int.Parse(args[1]),s0=int.Parse(args[2]),bad=0;
        var counts=new Dictionary<string,int>();int ruleIlliquid=0,ruleIlliquidButPlan=0;
        for(int i=0;i<n;i++)
        {
            var o=FinanceScenarios.Run(engine,s0+i,1);if(o.Violations.Count>0)bad++;
            counts[o.Verdict]=counts.GetValueOrDefault(o.Verdict)+1;if(!o.RulePlanLiquid){ruleIlliquid++;if(o.Verdict=="Plan")ruleIlliquidButPlan++;}
            Console.WriteLine("ROW "+JsonSerializer.Serialize(o));
        }
        Console.WriteLine($"FINANCE {n} scenarios, {bad} with violations; verdicts {string.Join(", ",counts.Select(kv=>kv.Key+"="+kv.Value))}; rule plan illiquid in {ruleIlliquid} (a liquid plan found instead in {ruleIlliquidButPlan})");
        return bad==0?0:1;
    }
    case "verify-evidence":   // verify-evidence <store> <publicKeysDir> [anchor.json]: chain, anchor, signatures, every file hash
    {
        var bad=EvidenceLog.Verify(args[1],args[2],args.Length>3?EvidenceLog.LoadAnchor(args[3]):null);
        Console.WriteLine(bad.Count==0?"EVIDENCE OK":"EVIDENCE FAILED: "+string.Join("; ",bad));return bad.Count==0?0:1;
    }
    case "isolation-broker":   // isolation-broker <socket> <allowedRoot> <uid[,uid]> [faults]: the only privileged component
    {
        if(!OperatingSystem.IsLinux()){Console.Error.WriteLine("Linux only");return 2;}
        var self=WorkerLauncher.Self(typeof(SelfTest).Assembly.Location);
        var cfg=new BrokerConfig([args[2]],args[3].Split(',').Select(uint.Parse).ToArray(),self.FileName,self.PrefixArgs,AllowFaultInjection:args.Length>4);
        Console.WriteLine("BROKER LISTENING "+args[1]);
        new IsolationBroker(args[1],cfg).Run(CancellationToken.None).GetAwaiter().GetResult();return 0;
    }
    case "rotate-key":   // rotate-key [keysDir]: new active evidence key; the old public key stays for verification
        Console.WriteLine("ACTIVE KEY "+new EvidenceKeyRing(args.ElementAtOrDefault(1)).Rotate());return 0;
    case "uncertainty-study":   // uncertainty-study <seeds> <products>: methods trained on 40 given scenarios, evaluated on 2000 unseen ones
    {
        int seeds=int.Parse(args[1]),np=int.Parse(args[2]);double level=args.Length>3?double.Parse(args[3],System.Globalization.CultureInfo.InvariantCulture):0.8;
        var methods=args.Length>4?args[4].Split(','):UncertainPlanning.Methods;
        foreach(var seed in Enumerable.Range(1,seeds))foreach(var method in methods)
        {
            var (u,test)=UncertainPlanning.World(seed,method,np,serviceLevel:level);var q=UncertainPlanning.Solve(u,20);if(q is null){Console.WriteLine($"ROW {{\"seed\":{seed},\"method\":\"{method}\",\"plan\":null}}");continue;}
            var prof=test.Select(d=>(double)Enumerable.Range(0,np).Sum(i=>UncertainPlanning.Profit(u.Products[i],q[i],d[i]))).OrderBy(v=>v).ToArray();
            var svc=Enumerable.Range(0,np).Select(i=>test.Count(d=>d[i]<=q[i])/(double)test.Count).ToArray();
            Console.WriteLine("ROW "+JsonSerializer.Serialize(new{seed,method,production=q,outOfSampleMean=Math.Round(prof.Average(),1),p5=prof[(int)(0.05*prof.Length)],worst=prof[0],
                cvar90=Math.Round(-prof.Take(prof.Length/10).Average(),1),minServiceProb=Math.Round(svc.Min(),3)}));
        }
        return 0;
    }
    case "sectors":   // sectors <seeds> <budget> [sizes]: factory handler on six synthetic sector presets
    {
        var e=new StandaloneEngine(Path.Combine(Path.GetTempPath(),"wowdi-sectors"));int seeds=int.Parse(args[1]);double budget=double.Parse(args[2],System.Globalization.CultureInfo.InvariantCulture);
        var sizes=args.Length>3?args[3].Split(',').Select(int.Parse).ToArray():[10,20];
        foreach(var sec in Sectors.Names)foreach(var n in sizes)for(int s=1;s<=seeds;s++)Console.WriteLine("ROW "+JsonSerializer.Serialize(Sectors.Run(e,sec,n,s,budget)));
        return 0;
    }
    case "recover":   // recover <store>: finalise requests left incomplete by a crashed supervisor
    {
        using var sup=new Supervisor(args[1],WorkerLauncher.Self(typeof(SelfTest).Assembly.Location));
        foreach(var r in sup.RecoverIncomplete())Console.WriteLine("RECOVERED "+JsonSerializer.Serialize(new{r.RequestId,verdict=r.Verdict.ToString(),r.Objective,r.Strategy}));
        return 0;
    }
    case "run":
    {
        var r=new StandaloneEngine(store).Decide(File.ReadAllBytes(args[1]));
        Console.WriteLine(JsonSerializer.Serialize(r,Json.Options));return r.Verdict is Verdict.Invalid?3:0;
    }
    case "selftest":
    {
        var engine=new StandaloneEngine(args[1]);var rows=new List<object>();int surprises=0;
        foreach(var (name,req,expect) in SelfTest.Requests(args.ElementAtOrDefault(2)))
        {
            var bytes=JsonSerializer.SerializeToUtf8Bytes(req,Json.Options);
            var r=engine.Decide(bytes);var ok=expect(r);if(!ok)surprises++;
            rows.Add(new{name,ok,verdict=r.Verdict.ToString(),r.InputAccepted,rejections=r.Rejections.Take(2),r.Strategy,r.Objective,r.Bound,r.GapPercent,r.MeetsRequiredEvidence,totalMs=Math.Round(r.Times.TotalMs),
                validateMs=Math.Round(r.Times.ValidateMs,1),solveMs=Math.Round(r.Times.SolveMs),verifyMs=Math.Round(r.Times.VerifyMs,1),boundMs=Math.Round(r.Times.BoundMs),
                detail=ok?null:r.Recommendation});
            Console.WriteLine("RESULT "+JsonSerializer.Serialize(rows[^1]));
        }
        Console.WriteLine($"SELFTEST {rows.Count} requests, {surprises} unexpected outcomes");return surprises==0?0:1;
    }
    case "shadow":   // shadow <products> <weeks> <seed> <secondsPerWeek>
    {
        var (e,r)=Shadow.Run(int.Parse(args[1]),int.Parse(args[2]),int.Parse(args[3]),double.Parse(args[4],System.Globalization.CultureInfo.InvariantCulture));
        foreach(var rep in new[]{e,r})Console.WriteLine("RESULT "+JsonSerializer.Serialize(rep with{Trace=[]},Json.Options).Replace("\n","").Replace("\r",""));
        Console.WriteLine("TRACE "+JsonSerializer.Serialize(new{engine=e.Trace,rule=r.Trace}));
        return 0;
    }
    default: Console.Error.WriteLine("usage: run <request.json> [store] | selftest <store> [solomonFile]");return 2;
}

static class SelfTest
{
    static RosterHandler.Data RosterData(Roster r)=>new(r.E,r.D,r.S,
        Enumerable.Range(0,r.D).Select(d=>Enumerable.Range(0,r.S).Select(s=>r.Need[d,s]).ToArray()).ToArray(),
        Enumerable.Range(0,r.E).Select(e=>Enumerable.Range(0,r.D).Select(d=>Enumerable.Range(0,r.S).Select(s=>r.Cost[e,d,s]).ToArray()).ToArray()).ToArray(),
        Enumerable.Range(0,r.E).Select(e=>Enumerable.Range(0,r.D).Select(d=>r.Unavailable[e,d]).ToArray()).ToArray(),r.MaxDays,r.ShortagePenalty);
    static DecisionRequest Req(string id,string family,object data,RequiredEvidence ev=RequiredEvidence.ExactFeasible,double budget=20)=>
        Make(id,family,JsonSerializer.SerializeToElement(data,Json.Options),ev,budget);
    static DecisionRequest Make(string id,string family,JsonElement el,RequiredEvidence ev,double budget)=>
        new("wowdi.engine.request/1",id,family,new(ev,budget,1,1024),el,Manifests.Governs(family)?Manifests.Synthetic(family,el):null);

    public static IEnumerable<(string,DecisionRequest,Func<DecisionResult,bool>)> Requests(string? solomon)
    {
        static bool Good(DecisionResult r)=>r.InputAccepted&&r.Verdict is Verdict.ExactFeasible or Verdict.CertifiedGap or Verdict.ProvenOptimal;
        static bool Rejected(DecisionResult r)=>!r.InputAccepted&&r.Rejections.Count>0&&r.Objective is null;
        var g=PlantV2.Generate(20,12,1,"base",true);var fd=FactoryIntake.FromPlant(g);
        yield return ("factory: base, budgets",Req("factory-base","factory",fd),Good);
        yield return ("factory: multi-breakdown",Req("factory-mb","factory",FactoryIntake.FromPlant(PlantV2.Generate(20,12,2,"multi-breakdown",true))),Good);
        // corrupted / incomplete / contradictory data must be rejected with a reason, never repaired by guessing
        yield return ("factory: BOM references unknown material",Req("bad-bom","factory",fd with{Products=[fd.Products[0] with{Bom=new Dictionary<string,long>{["M999"]=1}},..fd.Products.Skip(1)]}),Rejected);
        yield return ("factory: duplicate (contradictory) demand row",Req("bad-dup","factory",fd with{Demand=[..fd.Demand,fd.Demand[0] with{Quantity=fd.Demand[0].Quantity+5}]}),Rejected);
        yield return ("factory: negative demand",Req("bad-neg","factory",fd with{Demand=[fd.Demand[0] with{Quantity=-3},..fd.Demand.Skip(1)]}),Rejected);
        yield return ("factory: missing provenance source",Req("bad-src","factory",fd with{Demand=[fd.Demand[0] with{Source=""},..fd.Demand.Skip(1)]}),Rejected);
        yield return ("factory: unknown provenance kind",Req("bad-prov","factory",fd with{Demand=[fd.Demand[0] with{Provenance="guess"},..fd.Demand.Skip(1)]}),Rejected);
        yield return ("factory: two currencies",Req("bad-cur","factory",fd with{Currency="SAR/USD"}),Rejected);
        yield return ("factory: per-period array too short",Req("bad-len","factory",fd with{RegularHours=fd.RegularHours.Skip(1).ToList()}),Rejected);
        yield return ("factory: missing source of the cost tables",Req("bad-sources","factory",fd with{Sources=fd.Sources.Where(kv=>kv.Key!="offers").ToDictionary(kv=>kv.Key,kv=>kv.Value)}),Rejected);
        yield return ("factory: zero hours per unit",Req("bad-hours","factory",fd with{Products=[fd.Products[0] with{Hours=0},..fd.Products.Skip(1)]}),Rejected);
        var ta=FlowShop.Taillard("ta001",20,5,873654221);
        yield return ("flowshop: ta001, proof required",Req("fs-ta001","flowshop",new{jobs=20,machines=5,p=ta.P.Select(r=>r.Select(v=>(long)v).ToArray()).ToArray()},RequiredEvidence.ProvenOptimal,20),r=>r.Verdict==Verdict.ProvenOptimal&&r.Objective==1278);
        var ta3=FlowShop.Taillard("ta003",20,5,1866992158);
        yield return ("flowshop: ta003, proof required",Req("fs-ta003","flowshop",new{jobs=20,machines=5,p=ta3.P.Select(r=>r.Select(v=>(long)v).ToArray()).ToArray()},RequiredEvidence.ProvenOptimal,30),r=>r.Verdict==Verdict.ProvenOptimal&&r.Objective==1081);
        yield return ("flowshop: ragged matrix",Req("fs-bad","flowshop",new{jobs=3,machines=2,p=new[]{new long[]{1,2,3},new long[]{1,2}}}),Rejected);
        if(solomon is not null)
        {
            var p=Vrptw.ParseSolomon(solomon);
            var nodes=Enumerable.Range(0,p.Nodes).Select(i=>new{id=i,x=p.X[i],y=p.Y[i],demand=p.Demand[i],ready=p.Ready[i]/10,due=p.Due[i]/10,service=p.Service[i]/10}).ToList();
            yield return ("vrptw: Solomon "+p.Name,Req("vrp-"+p.Name.ToLowerInvariant(),"vrptw",new{vehicles=p.Vehicles,capacity=p.Capacity,nodes},RequiredEvidence.CertifiedGap,60),r=>Good(r)&&r.Bound is not null);
            yield return ("vrptw: demand above capacity",Req("vrp-bad","vrptw",new{vehicles=p.Vehicles,capacity=5,nodes}),Rejected);
        }
        var ls=LotSizingData.Generate(2000,20,2,7);
        long[][] J(long[,] a){var r=new long[a.GetLength(0)][];for(int i=0;i<r.Length;i++){r[i]=new long[a.GetLength(1)];for(int j=0;j<r[i].Length;j++)r[i][j]=a[i,j];}return r;}
        yield return ("lot-sizing: 2000 products × 20 periods",Req("ls-2000","lot-sizing",new{products=ls.P,periods=ls.T,resources=ls.R,demand=J(ls.D),unitCost=J(ls.Unit),holding=J(ls.Hold),setupCost=J(ls.Setup),usage=J(ls.A),setupUsage=J(ls.B),capacity=J(ls.Cap)},RequiredEvidence.CertifiedGap,30),r=>Good(r)&&r.Bound is not null);
        var js=JobShop.Taillard("ta01",15,15,840612802,398197754);
        yield return ("jobshop: Taillard ta01",Req("js-ta01","jobshop",new{jobs=15,machines=15,route=js.Route,duration=js.Dur},RequiredEvidence.CertifiedGap,20),r=>Good(r)&&r.Objective>=1231);
        yield return ("jobshop: route repeats a machine",Req("js-bad","jobshop",new{jobs=1,machines=2,route=new[]{new[]{0,0}},duration=new[]{new[]{1,2}}}),Rejected);
        var ro=Roster.Generate("r",50,28,1);
        yield return ("roster: 50 employees x 28 days, proof required",Req("roster-50","roster",RosterData(ro),RequiredEvidence.ProvenOptimal,30),r=>r.Verdict==Verdict.ProvenOptimal);
        yield return ("roster: negative need",Req("roster-bad","roster",RosterData(ro) with{Need=[[-1,1,1],..RosterData(ro).Need.Skip(1)]}),Rejected);
        yield return ("flexible-jobshop: alternative machines, setups, downtime, operators",Samples.Make("flexible-jobshop","fjsp-sample",4,budget:10),Good);
        yield return ("out of scope: unsupported family (multi-objective portfolio)",Req("unsupported","pareto-portfolio",new{assets=10}),r=>r.Verdict==Verdict.OutOfScope&&r.Objective is null);
        yield return ("out of scope: unknown contract",new DecisionRequest("other/9","x","factory",new(),JsonSerializer.SerializeToElement(new{})),r=>!r.InputAccepted);
    }
}
