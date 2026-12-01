using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using ScaleBench;
using WowDi.Research.Certificates;
using WowDi.Research.Decomposition;
using WowDi.Research.Families;
using WowDi.Research.Sparse;

namespace WowDi.Research.Engine;

/// <summary>One family = intake + strategies + exact verifier + certified bound. Handlers are independent and replaceable.</summary>
public interface IFamilyHandler
{
    string Family{get;}
    FamilyRun Run(JsonElement data,EnginePolicy policy,Selector selector,Action<string,string> artifact,ref Timer timer);
}

/// <summary>What a handler reports. Objective/Bound are minimisation values of the family's objective (for profit models:
/// cost - revenue). Bound is only set when it comes from an independently checked certificate.</summary>
public sealed record FamilyRun(bool Accepted,List<string> Rejections,bool OutOfScope,string? Strategy,bool Found,bool ExactValid,long Objective,
    long? Bound,string? BoundMethod,string? Plan,ProvenanceSummary? Provenance,string Detail);

public struct Timer
{
    private readonly Stopwatch _sw;private double _last;public double Validate,Select,Build,Solve,Verify,Bound;
    public Timer(){_sw=Stopwatch.StartNew();}
    public double Lap(){var now=_sw.Elapsed.TotalMilliseconds;var d=now-_last;_last=now;return d;}
}

public sealed class StandaloneEngine(string storeRoot,IEnumerable<IFamilyHandler>? extraHandlers=null)
{
    private readonly Dictionary<string,IFamilyHandler> _handlers=new(StringComparer.Ordinal)
    {
        ["factory"]=new FactoryHandler(),["flowshop"]=new FlowShopHandler(),["vrptw"]=new VrptwHandler(),["lot-sizing"]=new LotSizingHandler(),
        ["jobshop"]=new JobShopHandler(),["roster"]=new RosterHandler(),
    };
    public Selector Selector{get;}=new();
    private bool _init;
    private void Init(){if(_init)return;_init=true;foreach(var h in extraHandlers??[])_handlers[h.Family]=h;}
    public IReadOnlyCollection<string> Families=>_handlers.Keys;

    public DecisionResult Decide(byte[] requestBytes)
    {
        Init();
        var timer=new Timer();DecisionRequest? req;
        try{req=JsonSerializer.Deserialize<DecisionRequest>(requestBytes,Json.Options);}
        catch(JsonException ex){return Reject("?","?",[$"request is not a valid wowdi.engine.request/1 document: {ex.Message}"],timer);}
        if(req is null||req.Contract!="wowdi.engine.request/1")return Reject(req?.RequestId??"?",req?.Family??"?",["unsupported contract (expected wowdi.engine.request/1)"],timer);
        if(string.IsNullOrWhiteSpace(req.RequestId)||req.RequestId.Length>64||req.RequestId.Any(c=>!(char.IsAsciiLetterOrDigit(c)||c is '-' or '_')))
            return Reject("?",req.Family,["requestId must be 1..64 of [A-Za-z0-9_-]"],timer);
        if(!(req.Policy.BudgetSeconds is >0 and <=3600)||req.Policy.Cores is <1 or >64||req.Policy.MemoryMb is <64 or >65536)
            return Reject(req.RequestId,req.Family,["policy out of range (budget 0..3600 s, cores 1..64, memory 64..65536 MB)"],timer);
        if(!_handlers.TryGetValue(req.Family,out var h))
            return Finish(req,new FamilyRun(true,[],true,null,false,false,0,null,null,null,null,$"family '{req.Family}' is not supported; supported: {string.Join(", ",_handlers.Keys)}"),timer,[]);
        var dir=Path.Combine(storeRoot,req.RequestId);Directory.CreateDirectory(dir);
        var artifacts=new List<string>();
        void Artifact(string name,string content){File.WriteAllText(Path.Combine(dir,name),content);artifacts.Add(name);}
        File.WriteAllBytes(Path.Combine(dir,"request.json"),requestBytes);artifacts.Add("request.json");
        FamilyRun run;
        try{run=h.Run(req.Data,req.Policy,Selector,Artifact,ref timer);}
        catch(Exception ex) when(ex is not OutOfMemoryException){run=new(true,[],false,null,false,false,0,null,null,null,null,"engine failure: "+ex.GetType().Name+": "+ex.Message);}
        return Finish(req,run,timer,artifacts,dir);
    }

    private DecisionResult Reject(string id,string family,List<string> why,Timer t)=>
        new(id,family,Verdict.InputRejected,false,why,null,null,null,null,null,null,false,Plan.StopRule,new(t.Lap(),0,0,0,0,0,0),null,[],
            "Input rejected before modelling: "+string.Join("; ",why)+". No decision is proposed.");

    private DecisionResult Finish(DecisionRequest req,FamilyRun run,Timer timer,List<string> artifacts,string? dir=null)
    {
        if(!run.Accepted)return Reject(req.RequestId,req.Family,run.Rejections,timer);
        Verdict v;double? gap=null;
        if(run.OutOfScope)v=Verdict.OutOfScope;
        else if(!run.Found)v=Verdict.NoSolutionWithinResources;
        else if(!run.ExactValid)v=Verdict.Invalid;
        else if(run.Bound is {} b)
        {
            v=Verdict.Invalid;
            if(b>run.Objective)   // impossible for a valid bound: something upstream is wrong -> reject, never report
                run=run with{ExactValid=false,Bound=null,Detail=$"certified bound {b} exceeds the verified objective {run.Objective}: model, data or bound error; result rejected"};
            else{v=b==run.Objective?Verdict.ProvenOptimal:Verdict.CertifiedGap;gap=run.Objective==0?0:100.0*(run.Objective-b)/Math.Abs(run.Objective);}
        }
        else v=Verdict.ExactFeasible;
        bool meets=v is Verdict.ExactFeasible or Verdict.CertifiedGap or Verdict.ProvenOptimal&&(int)v>=(int)req.Policy.RequiredEvidence;
        var sw=Stopwatch.StartNew();
        var text=v switch
        {
            Verdict.OutOfScope=>"Out of scope: "+run.Detail+". The engine abstains instead of guessing.",
            Verdict.NoSolutionWithinResources=>"No verified plan within the budget. This is not a proof of infeasibility. "+run.Detail,
            Verdict.Invalid=>"The engine's candidate failed exact verification and is rejected. "+run.Detail,
            _=>(meets?"Recommended for review: ":"Below the required evidence; for information only: ")+
               $"verified objective {run.Objective}"+(run.Bound is {} bb?$", certified bound {bb} ({run.BoundMethod}), gap {gap:0.###}%":", no certified bound")+
               (run.Provenance is {} pv&&pv.ForecastShare>0?$". {pv.ForecastShare:P0} of the demand figures are forecasts/assumptions, not actuals":"")+
               ". Verified mathematics does not validate the input data; a person must approve before any execution."
        };
        var result=new DecisionResult(req.RequestId,req.Family,v,true,[],run.Strategy,run.Plan,run.Found&&run.ExactValid?run.Objective:null,run.Bound,gap,run.BoundMethod,meets,
            Plan.StopRule,new(timer.Validate,timer.Select,timer.Build,timer.Solve,timer.Verify,timer.Bound,0),run.Provenance,artifacts,text);
        if(dir is not null)
        {
            File.WriteAllText(Path.Combine(dir,"result.json"),JsonSerializer.Serialize(result,Json.Options));
            var sums=string.Join("\n",Directory.GetFiles(dir).Where(f=>!f.EndsWith("SHA256SUMS",StringComparison.Ordinal)).OrderBy(f=>f,StringComparer.Ordinal)
                .Select(f=>Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(f)))+"  "+Path.GetFileName(f)))+"\n";
            File.WriteAllText(Path.Combine(dir,"SHA256SUMS"),sums);
            result=result with{Times=result.Times with{StoreMs=sw.Elapsed.TotalMilliseconds},Artifacts=[..artifacts,"result.json","SHA256SUMS"]};
        }
        return result;
    }
}

// ---------------------------------------------------------------------------------------------- handlers

sealed class FactoryHandler:IFamilyHandler
{
    public string Family=>"factory";
    public FamilyRun Run(JsonElement data,EnginePolicy pol,Selector sel,Action<string,string> artifact,ref Timer t)
    {
        var (g,_,errors,prov)=FactoryIntake.Admit(data);t.Validate=t.Lap();
        if(g is null)return new(false,errors,false,null,false,false,0,null,null,null,null,"");
        t.Select=t.Lap();
        var m0=g.BuildModel();t.Build=t.Lap();
        // (l,S) cut rounds on the LP (<= 30% of budget), then MIP on the tightened model; fallback: departmental rule plan
        var sw=Stopwatch.StartNew();double budget=pol.BudgetSeconds;int threads=Math.Min(2,pol.Cores);
        while(sw.Elapsed.TotalSeconds<0.3*budget&&g.Cuts.Count<200_000)
        {
            var lp=HighsBridge.Solve(g.BuildModel(),true,budget,threads);if(lp.X is not {} x)break;
            var cuts=PlantCuts.Separate(g,x);if(cuts.Count==0)break;g.Cuts.AddRange(cuts);
        }
        var mc=g.BuildModel();
        var mip=HighsBridge.Solve(mc,false,Math.Max(1,budget-sw.Elapsed.TotalSeconds),threads,interruptAt:Math.Max(1,budget-sw.Elapsed.TotalSeconds));
        t.Solve=t.Lap();
        var candidates=new List<(string Name,long[] Plan)>{("departmental rule plan",g.Baseline("siloed"))};
        if(mip.X is {} mx)candidates.Insert(0,("(l,S)-tightened MIP (HiGHS)",mx.Select(v=>(long)Math.Round(v)).ToArray()));
        (string Name,long[] Plan,Q Obj)? best=null;
        foreach(var (name,plan) in candidates)
        {
            var c=SparseVerifier.Check(m0,plan,threads);   // the ORIGINAL model: cuts are never part of the acceptance test
            if(c.ExactFeasible&&(best is null||c.Objective<best.Value.Obj))best=(name,plan,c.Objective);
        }
        t.Verify=t.Lap();
        if(best is null)return new(true,[],false,"(l,S)+MIP",false,false,0,null,null,null,prov,"no candidate passed exact verification");
        var cutViol=PlantCuts.Violations(g,best.Value.Plan);
        long? bound=null;string? method=null;
        if(cutViol==0)
        {
            var lp=HighsBridge.Solve(mc,true,budget,threads);
            if(lp.RowDual is {} y&&SafeBound.Cleaned(mc,y).Bound is {} b){bound=(long)b.Ceiling();method="safe bound on LP duals of the (l,S)-tightened model";}
        }
        t.Bound=t.Lap();
        var obj=best.Value.Obj;
        artifact("plan.json",JsonSerializer.Serialize(new{best.Value.Name,departments=g.Breakdown(best.Value.Plan),columns=best.Value.Plan},Json.Options));
        return new(true,[],false,best.Value.Name,true,true,(long)obj.Floor(),bound,method,$"{g.P} products × {g.T} periods",prov,
            cutViol==0?"":"a verified plan violated a cut: bound withheld");
    }
}

sealed class FlowShopHandler:IFamilyHandler
{
    public sealed record Data(int Jobs,int Machines,long[][] P);
    public string Family=>"flowshop";
    public FamilyRun Run(JsonElement data,EnginePolicy pol,Selector sel,Action<string,string> artifact,ref Timer t)
    {
        Data? d;try{d=data.Deserialize<Data>(Json.Options);}catch(JsonException ex){return new(false,[ex.Message],false,null,false,false,0,null,null,null,null,"");}
        var err=new List<string>();
        if(d is null||d.Jobs is <1 or >500||d.Machines is <1 or >100)err.Add("jobs 1..500 and machines 1..100");
        else if(d.P is null||d.P.Length!=d.Machines||d.P.Any(r=>r is null||r.Length!=d.Jobs||r.Any(v=>v is <0 or >100_000)))err.Add("p must be machines × jobs with 0..100000");
        t.Validate=t.Lap();if(err.Count>0)return new(false,err,false,null,false,false,0,null,null,null,null,"");
        var f=new FlowShop{Name="request",Jobs=d!.Jobs,Machines=d.Machines,P=d.P!.Select(r=>r.Select(v=>(int)v).ToArray()).ToArray()};
        var plan=sel.Decide(new ProblemFeatures("flowshop",$"{f.Jobs}x{f.Machines}",f.Jobs*f.Machines,0,f.Jobs*f.Machines,1,false,pol.BudgetSeconds,pol.Cores,pol.RequiredEvidence));
        t.Select=t.Lap();t.Build=t.Lap();
        var igShare=pol.RequiredEvidence==RequiredEvidence.ProvenOptimal?0.3:1.0;
        var ig=FlowShopSearch.IteratedGreedy(f,TimeSpan.FromSeconds(pol.BudgetSeconds*igShare),1);
        long lb=FlowShopVerifier.LowerBound(f);string method="two-machine bound";
        int[] perm=ig.Permutation;long mk=ig.Makespan;
        if(mk>lb&&pol.RequiredEvidence==RequiredEvidence.ProvenOptimal)
        {
            var bb=FlowShopBnB.Solve(f,perm,mk,TimeSpan.FromSeconds(pol.BudgetSeconds*(1-igShare)));perm=bb.Permutation;mk=bb.Best;
            if(bb.Proven){lb=mk;method="exhaustive branch and bound";}else lb=Math.Max(lb,bb.RootBound);
        }
        t.Solve=t.Lap();
        var v=FlowShopVerifier.Check(f,perm,mk);t.Verify=t.Lap();t.Bound=t.Lap();
        artifact("plan.json",JsonSerializer.Serialize(new{sequence=perm,makespan=v.Makespan},Json.Options));
        return new(true,[],false,plan.Steps.FirstOrDefault()?.Strategy??"neh+iterated-greedy",true,v.Valid,v.Makespan,lb,method,$"{f.Jobs} jobs × {f.Machines} machines",null,v.Detail);
    }
}

sealed class VrptwHandler:IFamilyHandler
{
    public sealed record Customer(int Id,int X,int Y,int Demand,long Ready,long Due,long Service);
    /// <summary>Times and coordinates in the caller's units; the engine works in tenths (distance = floor(10 · euclid),
    /// times × 10) so that travel times and windows stay in the same integral unit.</summary>
    public sealed record Data(int Vehicles,int Capacity,IReadOnlyList<Customer> Nodes);
    public string Family=>"vrptw";
    public FamilyRun Run(JsonElement data,EnginePolicy pol,Selector sel,Action<string,string> artifact,ref Timer t)
    {
        Data? d;try{d=data.Deserialize<Data>(Json.Options);}catch(JsonException ex){return new(false,[ex.Message],false,null,false,false,0,null,null,null,null,"");}
        var err=new List<string>();
        if(d is null||d.Nodes is null||d.Nodes.Count is <2 or >127)err.Add("1..126 customers plus depot (id 0) are supported");
        else
        {
            if(d.Nodes.Select((n,i)=>n.Id!=i).Any(b=>b))err.Add("node ids must be 0..n consecutive, depot first");
            if(d.Vehicles<1||d.Capacity<1)err.Add("vehicles and capacity must be positive");
            if(d.Nodes.Any(n=>n.Demand<0||n.Ready<0||n.Due<n.Ready||n.Service<0||Math.Abs(n.X)>100_000||Math.Abs(n.Y)>100_000))err.Add("demand, windows and service must be non-negative and ready <= due; |coordinates| <= 100000");
            if(d.Nodes.Skip(1).Any(n=>n.Demand>d.Capacity))err.Add("a customer demand exceeds vehicle capacity (no feasible plan can exist)");
        }
        t.Validate=t.Lap();if(err.Count>0)return new(false,err,false,null,false,false,0,null,null,null,null,"");
        var nodes=d!.Nodes!;
        var p=new Vrptw{Name="request",Vehicles=d.Vehicles,Capacity=d.Capacity,X=nodes.Select(n=>n.X).ToArray(),Y=nodes.Select(n=>n.Y).ToArray(),
            Demand=nodes.Select(n=>n.Demand).ToArray(),Ready=nodes.Select(n=>n.Ready*10).ToArray(),Due=nodes.Select(n=>n.Due*10).ToArray(),Service=nodes.Select(n=>n.Service*10).ToArray()};
        t.Select=t.Lap();t.Build=t.Lap();
        var a=VrptwAlns.Solve(p,TimeSpan.FromSeconds(pol.BudgetSeconds*0.5),1);t.Solve=t.Lap();
        if(a.Routes is null)return new(true,[],false,"alns",false,false,0,null,null,null,null,"no complete route set found");
        var v=VrptwVerifier.Check(p,a.Routes,a.Distance);t.Verify=t.Lap();
        long? lb=null;string? method=null;
        var r=VrptwBound.Solve(p,a.Routes.Select(x=>(IReadOnlyList<int>)x),TimeSpan.FromSeconds(pol.BudgetSeconds*0.5));
        if(r.Cert is {} c)
        {
            var chk=VrptwBoundChecker.Check(p,c,TimeSpan.FromSeconds(Math.Max(30,pol.BudgetSeconds)));
            artifact("bound-certificate.json",JsonSerializer.Serialize(new{c.PiScaled,scale=VrptwBound.Scale,c.K,c.MinReducedCostScaled,c.BoundCeil,c.NgSize,checker=chk},Json.Options));
            if(chk.Valid&&c.BoundCeil<=v.Distance){lb=c.BoundCeil;method="ng-route Lasdon bound (independently re-priced)";}
        }
        t.Bound=t.Lap();
        artifact("plan.json",JsonSerializer.Serialize(new{routes=a.Routes,distanceTimes10=v.Distance},Json.Options));
        return new(true,[],false,"alns",true,v.Valid,v.Distance,lb,method,$"{p.Nodes-1} customers, {v.Routes} routes",null,v.Detail);
    }
}

sealed class LotSizingHandler:IFamilyHandler
{
    public sealed record Data(int Products,int Periods,int Resources,long[][] Demand,long[][] UnitCost,long[][] Holding,long[][] SetupCost,long[][] Usage,long[][] SetupUsage,long[][] Capacity);
    public string Family=>"lot-sizing";
    public FamilyRun Run(JsonElement data,EnginePolicy pol,Selector sel,Action<string,string> artifact,ref Timer t)
    {
        Data? d;try{d=data.Deserialize<Data>(Json.Options);}catch(JsonException ex){return new(false,[ex.Message],false,null,false,false,0,null,null,null,null,"");}
        var err=new List<string>();
        bool Shape(long[][]? a,int r,int c,string n){if(a is null||a.Length!=r||a.Any(x=>x is null||x.Length!=c||x.Any(v=>v is <0 or >1_000_000))){err.Add($"{n} must be {r}×{c} with 0..1e6");return false;}return true;}
        if(d is null||d.Products is <1 or >1_000_000||d.Periods is <1 or >100||d.Resources is <1 or >10)err.Add("products 1..1e6, periods 1..100, resources 1..10");
        else{Shape(d.Demand,d.Products,d.Periods,"demand");Shape(d.UnitCost,d.Products,d.Periods,"unitCost");Shape(d.Holding,d.Products,d.Periods,"holding");Shape(d.SetupCost,d.Products,d.Periods,"setupCost");
             Shape(d.Usage,d.Products,d.Resources,"usage");Shape(d.SetupUsage,d.Products,d.Resources,"setupUsage");Shape(d.Capacity,d.Resources,d.Periods,"capacity");}
        t.Validate=t.Lap();if(err.Count>0)return new(false,err,false,null,false,false,0,null,null,null,null,"");
        long[,] M2(long[][] a){var r=new long[a.Length,a[0].Length];for(int i=0;i<a.Length;i++)for(int j=0;j<a[0].Length;j++)r[i,j]=a[i][j];return r;}
        var m=new LotSizingData{P=d!.Products,T=d.Periods,R=d.Resources,D=M2(d.Demand),Unit=M2(d.UnitCost),Hold=M2(d.Holding),Setup=M2(d.SetupCost),A=M2(d.Usage),B=M2(d.SetupUsage),Cap=M2(d.Capacity)};
        for(int p=0;p<m.P;p++){long s=0;for(int tt=0;tt<m.T;tt++)s+=m.D[p,tt];if(s>=LotSizingData.M)return new(true,[],true,null,false,false,0,null,null,null,null,"cumulative demand per product must stay below 10000 for the certified Wagner-Whitin route");}
        t.Select=t.Lap();var sm=m.BuildModel();t.Build=t.Lap();
        var r=LagrangianLotSizing.Run(m,200,Math.Min(2,pol.Cores));t.Solve=t.Lap();
        var x=m.Assignment(r.BestPlan);var c=SparseVerifier.Check(sm,x,Math.Min(2,pol.Cores));t.Verify=t.Lap();
        long? lb=r.CertificateValid?(long)Q.Of(r.CertifiedBoundNumerator,r.Denominator).Ceiling():null;t.Bound=t.Lap();
        return new(true,[],false,"lagrangian (Wagner-Whitin, certified potentials)",true,c.ExactFeasible,(long)c.Objective.Floor(),lb,lb is null?null:"Lagrangian bound with checked shortest-path potentials",
            $"{m.P} products × {m.T} periods × {m.R} resources",null,c.ExactFeasible?"ok":"plan failed exact verification");
    }
}

public sealed class JobShopHandler:IFamilyHandler
{
    public sealed record Data(int Jobs,int Machines,int[][] Route,int[][] Duration);
    public string Family=>"jobshop";
    public FamilyRun Run(JsonElement data,EnginePolicy pol,Selector sel,Action<string,string> artifact,ref Timer t)
    {
        Data? d;try{d=data.Deserialize<Data>(Json.Options);}catch(JsonException ex){return new(false,[ex.Message],false,null,false,false,0,null,null,null,null,"");}
        var err=new List<string>();
        if(d is null||d.Jobs is <1 or >200||d.Machines is <1 or >100)err.Add("jobs 1..200 and machines 1..100");
        else if(d.Route is null||d.Duration is null||d.Route.Length!=d.Jobs||d.Duration.Length!=d.Jobs)err.Add("route and duration need one row per job");
        else for(int j=0;j<d.Jobs;j++)
        {
            if(d.Route[j] is null||d.Duration[j] is null||d.Route[j].Length!=d.Machines||d.Duration[j].Length!=d.Machines){err.Add($"job {j}: one operation per machine");continue;}
            if(d.Route[j].OrderBy(x=>x).Where((x,i)=>x!=i).Any())err.Add($"job {j}: route must visit every machine exactly once");
            if(d.Duration[j].Any(x=>x is <0 or >100_000))err.Add($"job {j}: durations must be 0..100000");
        }
        t.Validate=t.Lap();if(err.Count>0)return new(false,err,false,null,false,false,0,null,null,null,null,"");
        var js=new JobShop{Name="request",Jobs=d!.Jobs,Machines=d.Machines,Route=d.Route!,Dur=d.Duration!};
        var plan=sel.Decide(new ProblemFeatures("jobshop",$"{js.Jobs}x{js.Machines}",js.Jobs*js.Machines,0,js.Jobs*js.Machines,1,false,pol.BudgetSeconds,pol.Cores,pol.RequiredEvidence));
        t.Select=t.Lap();t.Build=t.Lap();
        if(plan.Abstain)return new(true,[],true,null,false,false,0,null,null,null,null,plan.Reason);
        var c=JobShopSolvers.CpSat(js,pol.BudgetSeconds,Math.Min(pol.Cores,8));t.Solve=t.Lap();
        if(c.Start is null)return new(true,[],false,"cp-sat",false,false,0,null,null,null,null,c.Status);
        var v=JobShopVerifier.Check(js,c.Start,c.Makespan);t.Verify=t.Lap();var lb=JobShopVerifier.LowerBound(js);t.Bound=t.Lap();
        artifact("plan.json",JsonSerializer.Serialize(new{start=c.Start,makespan=v.Makespan,engineClaim=c.Status},Json.Options));
        return new(true,[],false,"cp-sat",true,v.Valid,v.Makespan,lb,"one-machine preemptive bound",$"{js.Jobs} jobs x {js.Machines} machines",null,v.Detail);
    }
}

public sealed class RosterHandler:IFamilyHandler
{
    public sealed record Data(int Employees,int Days,int Shifts,int[][] Need,long[][][] Cost,bool[][] Unavailable,int MaxDays,long ShortagePenalty);
    public string Family=>"roster";
    public FamilyRun Run(JsonElement data,EnginePolicy pol,Selector sel,Action<string,string> artifact,ref Timer t)
    {
        Data? d;try{d=data.Deserialize<Data>(Json.Options);}catch(JsonException ex){return new(false,[ex.Message],false,null,false,false,0,null,null,null,null,"");}
        var err=new List<string>();
        if(d is null||d.Employees is <1 or >2000||d.Days is <1 or >366||d.Shifts is <1 or >6)err.Add("employees 1..2000, days 1..366, shifts 1..6");
        else
        {
            if(d.Need is null||d.Need.Length!=d.Days||d.Need.Any(r=>r is null||r.Length!=d.Shifts||r.Any(x=>x<0)))err.Add("need must be days x shifts, >= 0");
            if(d.Cost is null||d.Cost.Length!=d.Employees||d.Cost.Any(e=>e is null||e.Length!=d.Days||e.Any(r=>r is null||r.Length!=d.Shifts||r.Any(x=>x is <0 or >1_000_000))))err.Add("cost must be employees x days x shifts, 0..1e6");
            if(d.Unavailable is null||d.Unavailable.Length!=d.Employees||d.Unavailable.Any(r=>r is null||r.Length!=d.Days))err.Add("unavailable must be employees x days");
            if(d.MaxDays<0||d.ShortagePenalty is <0 or >100_000_000)err.Add("maxDays >= 0 and shortagePenalty 0..1e8 (explicit: no default is assumed)");
        }
        t.Validate=t.Lap();if(err.Count>0)return new(false,err,false,null,false,false,0,null,null,null,null,"");
        var r=new Roster{Name="request",E=d!.Employees,D=d.Days,S=d.Shifts,Need=To2(d.Need!),Cost=To3(d.Cost!),Unavailable=To2b(d.Unavailable!),MaxDays=d.MaxDays,ShortagePenalty=d.ShortagePenalty};
        t.Select=t.Lap();t.Build=t.Lap();
        var c=RosterSolvers.CpSat(r,pol.BudgetSeconds,Math.Min(pol.Cores,8));t.Solve=t.Lap();
        int[][]? a=c.Assign;string strat="cp-sat";
        var g=RosterSolvers.Greedy(r);
        if(a is null||RosterVerifier.Check(r,g.Assign!).Cost<RosterVerifier.Check(r,a).Cost){a=g.Assign;strat="greedy (better verified candidate)";}
        var v=RosterVerifier.Check(r,a!);t.Verify=t.Lap();
        var lp=RosterBound.Certify(r);long lb=Math.Max(RosterVerifier.LowerBound(r),lp.Bound??long.MinValue);t.Bound=t.Lap();
        artifact("plan.json",JsonSerializer.Serialize(new{assignment=a,cost=v.Cost,shortage=v.Shortage},Json.Options));
        return new(true,[],false,strat,true,v.Valid,v.Cost,lb,lp.Bound is null?"coverage relaxation":"exact LP safe bound",$"{r.E} employees x {r.D} days",null,v.Detail);
        static int[,] To2(int[][] a){var m=new int[a.Length,a[0].Length];for(int i=0;i<a.Length;i++)for(int j=0;j<a[0].Length;j++)m[i,j]=a[i][j];return m;}
        static bool[,] To2b(bool[][] a){var m=new bool[a.Length,a[0].Length];for(int i=0;i<a.Length;i++)for(int j=0;j<a[0].Length;j++)m[i,j]=a[i][j];return m;}
        static long[,,] To3(long[][][] a){var m=new long[a.Length,a[0].Length,a[0][0].Length];for(int i=0;i<a.Length;i++)for(int j=0;j<a[0].Length;j++)for(int k=0;k<a[0][0].Length;k++)m[i,j,k]=a[i][j][k];return m;}
    }
}
