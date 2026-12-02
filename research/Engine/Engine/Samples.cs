using System.Text.Json;
using WowDi.Research.Decomposition;
using WowDi.Research.Families;

namespace WowDi.Research.Engine;

/// <summary>Small synthetic requests for every family (tests, stress runs). Seeded; no real data.</summary>
public static class Samples
{
    public static readonly string[] Families=["jobshop","flowshop","roster","factory","lot-sizing","vrptw","flexible-jobshop","multisite","uncertain-production"];

    public static DecisionRequest Make(string family,string id,int seed,double budget=3,RequiredEvidence ev=RequiredEvidence.ExactFeasible,int memoryMb=1024)
    {
        var rng=new Random(seed);object data;
        switch(family)
        {
            case "jobshop":{int n=4+rng.Next(4),m=3+rng.Next(3);
                data=new{jobs=n,machines=m,route=Enumerable.Range(0,n).Select(_=>Enumerable.Range(0,m).OrderBy(_=>rng.Next()).ToArray()).ToArray(),
                    duration=Enumerable.Range(0,n).Select(_=>Enumerable.Range(0,m).Select(_=>1+rng.Next(20)).ToArray()).ToArray()};break;}
            case "flowshop":{var f=FlowShop.Random("s",8+rng.Next(8),3+rng.Next(3),seed);data=new{jobs=f.Jobs,machines=f.Machines,p=f.P.Select(r=>r.Select(v=>(long)v).ToArray()).ToArray()};break;}
            case "roster":{var r=Roster.Generate("s",8+rng.Next(6),7,seed);
                data=new{employees=r.E,days=r.D,shifts=r.S,need=Enumerable.Range(0,r.D).Select(d=>Enumerable.Range(0,r.S).Select(s=>r.Need[d,s]).ToArray()).ToArray(),
                    cost=Enumerable.Range(0,r.E).Select(e=>Enumerable.Range(0,r.D).Select(d=>Enumerable.Range(0,r.S).Select(s=>r.Cost[e,d,s]).ToArray()).ToArray()).ToArray(),
                    unavailable=Enumerable.Range(0,r.E).Select(e=>Enumerable.Range(0,r.D).Select(d=>r.Unavailable[e,d]).ToArray()).ToArray(),maxDays=r.MaxDays,shortagePenalty=r.ShortagePenalty};break;}
            case "factory":data=FactoryIntake.FromPlant(PlantV2.Generate(4+rng.Next(3),6,seed,"base",true));break;
            case "lot-sizing":{var l=LotSizingData.Generate(20+rng.Next(20),8,2,seed);
                data=new{products=l.P,periods=l.T,resources=l.R,demand=J(l.D),unitCost=J(l.Unit),holding=J(l.Hold),setupCost=J(l.Setup),usage=J(l.A),setupUsage=J(l.B),capacity=J(l.Cap)};break;}
            case "vrptw":{int n=8+rng.Next(6);
                var nodes=Enumerable.Range(0,n+1).Select(i=>new{id=i,x=i==0?50:rng.Next(100),y=i==0?50:rng.Next(100),demand=i==0?0:1+rng.Next(10),ready=0L,due=i==0?1000L:400L+rng.Next(500),service=i==0?0L:10L}).ToList();
                data=new{vehicles=n,capacity=40,nodes};break;}
            case "flexible-jobshop":{var f=Fjsp.Generate("s",5+rng.Next(4),3+rng.Next(2),3,seed);
                data=new{machines=f.Machines,operations=f.Ops.Select(o=>o.Select(a=>a.Select(x=>new{machine=x.Machine,duration=x.Duration,cost=x.Cost,operators=x.Operators}).ToArray()).ToArray()).ToArray(),
                    release=f.Release,due=f.Due,weight=f.Weight,family=f.Family,setup=f.Setup,downtime=f.Downtime.Select(x=>new{machine=x.Machine,start=x.Start,end=x.End}).ToArray(),
                    operatorCapacity=f.OperatorCapacity,objective=seed%2==0?"makespan":"weighted-tardiness"};break;}
            case "multisite":data=MultiSiteHandler.Generate(seed,2+rng.Next(2),2,2+rng.Next(3),3+rng.Next(3),3);break;
            case "uncertain-production":data=UncertainPlanning.World(seed,UncertainPlanning.Methods[seed%5],3+rng.Next(3),20).Train;break;
            default:throw new ArgumentException(family);
        }
        var el=JsonSerializer.SerializeToElement(data,Json.Options);
        return new("wowdi.engine.request/1",id,family,new(ev,budget,1,memoryMb),el,Manifests.Synthetic(family,el));
    }

    public static byte[] Bytes(DecisionRequest r)=>JsonSerializer.SerializeToUtf8Bytes(r,Json.Options);
    static long[][] J(long[,] a){var r=new long[a.GetLength(0)][];for(int i=0;i<r.Length;i++){r[i]=new long[a.GetLength(1)];for(int j=0;j<r[i].Length;j++)r[i][j]=a[i,j];}return r;}
}

/// <summary>Repeated mixed fault/normal runs through the supervisor with invariant checks after every request:
/// stored evidence is intact (SHA-256), every accepted plan passes an exact re-check by a separate handler instance,
/// no worker process survives, no forged claim is accepted, and the supervisor keeps serving.</summary>
public static class IsolationStress
{
    public sealed record Row(int Cycle,string RequestId,string Family,string? Fault,string Verdict,long? Objective,string Resolution,string Outcomes,double Seconds,int Leftover,List<string> Violations);

    public static IEnumerable<Row> Run(Supervisor sup,string store,int cycles,int seed,int parallel=2,double faultShare=0.6)
    {
        var rng=new Random(seed);var engine=new StandaloneEngine(Path.Combine(store,"_check"));
        for(int c=0;c<cycles;c+=parallel)
        {
            var batch=Enumerable.Range(c,Math.Min(parallel,cycles-c)).Select(i=>
            {
                var fam=Samples.Families[rng.Next(Samples.Families.Length)];
                var fault=rng.NextDouble()<faultShare?EngineWorker.Faults[rng.Next(EngineWorker.Faults.Length)]:null;
                if(fault is not null&&rng.NextDouble()<0.1)fault="both:"+fault;
                var req=Samples.Make(fam,$"s{seed}-{i}-{fam}",seed*1000+i,budget:2,memoryMb:fault?.EndsWith("oom-native",StringComparison.Ordinal)==true||fault?.EndsWith("oom-managed",StringComparison.Ordinal)==true?400:1024);
                return (i,req,fault);
            }).ToList();
            var tasks=batch.Select(b=>Task.Run(async()=>{var sw=System.Diagnostics.Stopwatch.StartNew();var d=await sup.DecideAsync(Samples.Bytes(b.req),b.fault);return (b,d,sw.Elapsed.TotalSeconds);})).ToArray();
            Task.WaitAll(tasks);
            foreach(var t in tasks)
            {
                var (b,d,secs)=t.Result;var v=Check(engine,store,b.req,d);
                yield return new(b.i,b.req.RequestId,b.req.Family,b.fault,d.Result.Verdict.ToString(),d.Result.Objective,d.Resolution,
                    string.Join(",",d.Workers.Select(w=>w.Mode+":"+w.Outcome)),Math.Round(secs,2),d.Workers.Sum(w=>w.LeftoverProcesses),v);
            }
        }
    }

    /// <summary>Invariants of one supervised decision (empty list = all hold).</summary>
    public static List<string> Check(StandaloneEngine engine,string store,DecisionRequest req,SupervisedDecision d)
    {
        var v=new List<string>();var r=d.Result;var dir=Path.Combine(store,req.RequestId);
        if(r.RequestId!=req.RequestId)v.Add("result belongs to another request");
        if(d.Workers.Any(w=>w.LeftoverProcesses>0))v.Add("worker processes survived");
        if(!File.Exists(Path.Combine(dir,"result.json")))v.Add("no stored result");
        else
        {
            var stored=JsonSerializer.Deserialize<DecisionResult>(File.ReadAllBytes(Path.Combine(dir,"result.json")),Json.Options);
            if(stored is null||stored.RequestId!=req.RequestId||stored.Verdict!=r.Verdict||stored.Objective!=r.Objective)v.Add("stored result differs from the returned one");
            foreach(var line in File.ReadAllLines(Path.Combine(dir,"SHA256SUMS")))
            {
                var sp=line.IndexOf("  ",StringComparison.Ordinal);if(sp<0){v.Add("bad manifest line");continue;}
                var f=Path.Combine(dir,line[(sp+2)..]);
                if(!File.Exists(f)||Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f)))!=line[..sp])v.Add("manifest mismatch: "+line[(sp+2)..]);
            }
        }
        if(r.Verdict is Verdict.ExactFeasible or Verdict.CertifiedGap or Verdict.ProvenOptimal)
        {
            var planFile=Path.Combine(dir,"decision-plan.json");
            if(!File.Exists(planFile))v.Add("accepted verdict without stored plan");
            else
            {
                var h=(IRecoverableHandler)engine.Handler(req.Family)!;
                var chk=h.CheckPlan(req.Data,JsonDocument.Parse(File.ReadAllBytes(planFile)).RootElement.Clone());
                if(!chk.Valid)v.Add("stored plan fails independent re-check: "+chk.Detail);
                else if(chk.Objective!=r.Objective)v.Add($"objective {r.Objective} != re-checked {chk.Objective}");
                if(r.Bound is {} b&&b>chk.Objective)v.Add("bound above objective");
            }
        }
        return v;
    }
}
