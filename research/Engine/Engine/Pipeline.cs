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

/// <summary>A handler that can be run in an isolated worker process: (1) its plans can be re-verified by the supervisor
/// from the request data alone, (2) it has a cheap fallback strategy used when the main worker fails.</summary>
public interface IRecoverableHandler:IFamilyHandler
{
    /// <summary>Exact verification of a plan document (the handler's own candidate format) against the request data.
    /// Never throws: any malformed plan is simply invalid.</summary>
    PlanCheck CheckPlan(JsonElement data,JsonElement plan);
    FamilyRun RunFallback(JsonElement data,EnginePolicy policy,Action<string,string> artifact,ref Timer timer);
    /// <summary>Independent re-check of a journaled lower bound (minimisation) from the request data and its certificate.
    /// False when the method is unknown, the certificate is missing/incomplete, or it does not support the value.</summary>
    bool CheckBound(JsonElement data,string method,long value,JsonElement? certificate)=>false;
}

public sealed record PlanCheck(bool Valid,long Objective,string Detail);

/// <summary>What a handler reports. Objective/Bound are minimisation values of the family's objective (for profit models:
/// cost - revenue). Bound is only set when it comes from an independently checked certificate. Candidate is the plan in
/// the handler's own format (what <see cref="IRecoverableHandler.CheckPlan"/> accepts).</summary>
public sealed record FamilyRun(bool Accepted,List<string> Rejections,bool OutOfScope,string? Strategy,bool Found,bool ExactValid,long Objective,
    long? Bound,string? BoundMethod,string? Plan,ProvenanceSummary? Provenance,string Detail)
{
    public JsonElement? Candidate{get;init;}
    /// <summary>Set only together with Found=false and an independently checkable certificate (Detail).</summary>
    public bool ProvenInfeasible{get;init;}
    public static FamilyRun Rejected(List<string> why)=>new(false,why,false,null,false,false,0,null,null,null,null,"");
}

public struct Timer
{
    private readonly Stopwatch _sw;private double _last;public double Validate,Select,Build,Solve,Verify,Bound;
    public Timer(){_sw=Stopwatch.StartNew();}
    public double Lap(){var now=_sw.Elapsed.TotalMilliseconds;var d=now-_last;_last=now;return d;}
    public readonly StageTimes Times=>new(Validate,Select,Build,Solve,Verify,Bound,0);
}

public sealed class StandaloneEngine(string storeRoot,IEnumerable<IFamilyHandler>? extraHandlers=null)
{
    private readonly Dictionary<string,IFamilyHandler> _handlers=new(StringComparer.Ordinal)
    {
        ["factory"]=new FactoryHandler(),["flowshop"]=new FlowShopHandler(),["vrptw"]=new VrptwHandler(),["lot-sizing"]=new LotSizingHandler(),
        ["jobshop"]=new JobShopHandler(),["roster"]=new RosterHandler(),["flexible-jobshop"]=new FlexibleJobShopHandler(),["multisite"]=new MultiSiteHandler(),["uncertain-production"]=new UncertainHandler(),
    };
    public Selector Selector{get;}=new();
    private bool _init;
    private void Init(){if(_init)return;_init=true;foreach(var h in extraHandlers??[])_handlers[h.Family]=h;}
    public IReadOnlyCollection<string> Families{get{Init();return _handlers.Keys;}}
    public IFamilyHandler? Handler(string family){Init();return _handlers.GetValueOrDefault(family);}

    /// <summary>Request-level checks shared by the in-process engine and the isolating supervisor. Returns a final result
    /// when the request must not reach any handler (rejected or unsupported family), otherwise null.</summary>
    public DecisionResult? Precheck(byte[] requestBytes,out DecisionRequest? request)
    {
        Init();var timer=new Timer();request=null;DecisionRequest? req;
        try{req=JsonSerializer.Deserialize<DecisionRequest>(requestBytes,Json.Options);}
        catch(JsonException ex){return Reject("?","?",[$"request is not a valid wowdi.engine.request/1 document: {ex.Message}"],timer);}
        if(req is null||req.Contract!="wowdi.engine.request/1")return Reject(req?.RequestId??"?",req?.Family??"?",["unsupported contract (expected wowdi.engine.request/1)"],timer);
        if(string.IsNullOrWhiteSpace(req.RequestId)||req.RequestId.Length>64||req.RequestId.Any(c=>!(char.IsAsciiLetterOrDigit(c)||c is '-' or '_')))
            return Reject("?",req.Family,["requestId must be 1..64 of [A-Za-z0-9_-]"],timer);
        if(req.Policy is null||!(req.Policy.BudgetSeconds is >0 and <=3600)||req.Policy.Cores is <1 or >64||req.Policy.MemoryMb is <64 or >65536)
            return Reject(req.RequestId,req.Family,["policy out of range (budget 0..3600 s, cores 1..64, memory 64..65536 MB)"],timer);
        if(req.Family is not null&&_handlers.ContainsKey(req.Family)&&Manifests.Validate(req.Family,req.Manifest,req.Data,req.Policy) is {Count:>0} why)
            return Reject(req.RequestId,req.Family,why,timer);
        request=req;
        if(!_handlers.ContainsKey(req.Family??""))
            return Finish(req,new FamilyRun(true,[],true,null,false,false,0,null,null,null,null,$"family '{req.Family}' is not supported; supported: {string.Join(", ",_handlers.Keys)}"),timer.Times,[]);
        return null;
    }

    public DecisionResult Decide(byte[] requestBytes)
    {
        var pre=Precheck(requestBytes,out var req);if(pre is not null)return pre;
        if(req!.Policy.RequireIsolation)   // the in-process engine isolates nothing: refuse instead of silently running unisolated
            return Reject(req.RequestId,req.Family,["the request requires worker isolation; the in-process engine provides none (use the supervisor with a sandbox)"],new Timer());
        var dir=Path.Combine(storeRoot,req!.RequestId);Directory.CreateDirectory(dir);
        var artifacts=new List<string>();
        File.WriteAllBytes(Path.Combine(dir,"request.json"),requestBytes);artifacts.Add("request.json");
        var (run,times)=Execute(req,false,(name,content)=>{File.WriteAllText(Path.Combine(dir,name),content);artifacts.Add(name);});
        return Finish(req,run,times,artifacts,dir);
    }

    /// <summary>Runs the family handler (main or fallback strategy). Exceptions become a failed run, never a decision.</summary>
    public (FamilyRun Run,StageTimes Times) Execute(DecisionRequest req,bool fallback,Action<string,string> artifact)
    {
        Init();var timer=new Timer();var h=_handlers[req.Family];FamilyRun run;
        try
        {
            if(!fallback)run=h.Run(req.Data,req.Policy,Selector,artifact,ref timer);
            else if(h is IRecoverableHandler rh)run=rh.RunFallback(req.Data,req.Policy,artifact,ref timer);
            else run=new(true,[],false,null,false,false,0,null,null,null,null,"no fallback strategy for this family");
        }
        catch(Exception ex) when(ex is not OutOfMemoryException){run=new(true,[],false,null,false,false,0,null,null,null,null,"engine failure: "+ex.GetType().Name+": "+ex.Message);}
        if(run.Provenance is null&&req.Manifest is {} man)run=run with{Provenance=Manifests.Summary(man)};   // per-table kinds (factory: per demand row)
        return (run,timer.Times);
    }

    private static DecisionResult Reject(string id,string family,List<string> why,Timer t)=>
        new(id,family,Verdict.InputRejected,false,why,null,null,null,null,null,null,false,Plan.StopRule,new(t.Lap(),0,0,0,0,0,0),null,[],
            "Input rejected before modelling: "+string.Join("; ",why)+". No decision is proposed.");

    /// <summary>The single place where a verdict is derived from a run. Used by the in-process engine and by the
    /// supervisor (which passes only runs whose candidate it has re-verified itself).</summary>
    public static DecisionResult Finish(DecisionRequest req,FamilyRun run,StageTimes times,List<string> artifacts,string? dir=null,string? note=null)
    {
        if(!run.Accepted)return Reject(req.RequestId,req.Family,run.Rejections,new Timer());
        Verdict v;double? gap=null;
        if(run.OutOfScope)v=Verdict.OutOfScope;
        else if(!run.Found&&run.ProvenInfeasible)v=Verdict.ProvenInfeasible;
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
            Verdict.ProvenInfeasible=>"No executable plan exists for these data (independently checkable certificate). "+run.Detail,
            Verdict.Invalid=>"The engine's candidate failed exact verification and is rejected. "+run.Detail,
            _=>(meets?"Recommended for review: ":"Below the required evidence; for information only: ")+
               $"verified objective {run.Objective}"+(run.Bound is {} bb?$", certified bound {bb} ({run.BoundMethod}), gap {gap:0.###}%":", no certified bound")+
               (run.Provenance is {} pv&&pv.ForecastShare>0?$". {pv.ForecastShare:P0} of the demand figures are forecasts/assumptions, not actuals":"")+
               ". Verified mathematics does not validate the input data; a person must approve before any execution."
        };
        if(note is not null)text+=" "+note;
        var result=new DecisionResult(req.RequestId,req.Family,v,true,[],run.Strategy,run.Plan,run.Found&&run.ExactValid?run.Objective:null,run.Bound,gap,run.BoundMethod,meets,
            Plan.StopRule,times,run.Provenance,artifacts,text);
        if(dir is not null)
        {
            File.WriteAllText(Path.Combine(dir,"result.json"),JsonSerializer.Serialize(result,Json.Options));
            result=result with{Times=result.Times with{StoreMs=sw.Elapsed.TotalMilliseconds},Artifacts=[..artifacts,"result.json","SHA256SUMS"]};
            WriteSums(dir);
        }
        return result;
    }

    /// <summary>SHA-256 manifest over every file of the request directory (recursive, ordinal order, '/' separators).</summary>
    public static void WriteSums(string dir)
    {
        var files=Directory.GetFiles(dir,"*",SearchOption.AllDirectories).Where(f=>Path.GetFileName(f)!="SHA256SUMS")
            .Select(f=>(Full:f,Rel:Path.GetRelativePath(dir,f).Replace('\\','/'))).OrderBy(x=>x.Rel,StringComparer.Ordinal);
        var sums=string.Join("\n",files.Select(x=>Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(x.Full)))+"  "+x.Rel))+"\n";
        File.WriteAllText(Path.Combine(dir,"SHA256SUMS"),sums);
    }
}

// ---------------------------------------------------------------------------------------------- handlers
// Every handler: strict intake -> strategies -> exact verification of every candidate -> bound only from a checked
// certificate. Candidates are offered to the incumbent journal as soon as they exist (no-op outside a worker process),
// so that a crash or kill loses at most the work since the last incumbent.

static class PlanJson
{
    public static JsonElement Of(object o)=>JsonSerializer.SerializeToElement(o,Json.Options);
    public static T Get<T>(JsonElement plan,string name)=>plan.GetProperty(name).Deserialize<T>(Json.Options)??throw new JsonException(name+" is null");
    public static PlanCheck Guard(Func<PlanCheck> f){try{return f();}catch(Exception ex) when(ex is not OutOfMemoryException){return new(false,0,"malformed plan: "+ex.GetType().Name+": "+ex.Message);}}
}

sealed class FactoryHandler:IRecoverableHandler
{
    public string Family=>"factory";

    /// <summary>Acceptance test of a full plan vector: exact on the ORIGINAL model (cuts never count) and, when the request
    /// carries finance data, the independent per-period cash-flow check (reserve and credit limit in every period).</summary>
    static (bool Ok,Q Obj,string Why) Accept(FactoryData f,PlantV2 g,SparseModel m0,long[] x,int threads)
    {
        if(x.Length!=m0.Columns)return (false,Q.Zero,$"plan has {x.Length} columns, model has {m0.Columns}");
        var c=SparseVerifier.Check(m0,x,threads);if(!c.ExactFeasible)return (false,Q.Zero,"not exactly feasible on the original model");
        if(f.Finance is not null&&Liquidity.Check(f,g,x) is {Ok:false} cash)return (false,Q.Zero,"liquidity: "+cash.Detail);
        if(FactoryKpi.Violation(f,FactoryKpi.Of(f,g,x)) is {} lim)return (false,Q.Zero,"limit: "+lim);   // independent of the model's limit rows
        if(FactoryKpi.SectorViolation(f,g,x) is {} sec)return (false,Q.Zero,"sector rule: "+sec);
        return (true,c.Objective,"ok");
    }

    /// <summary>No executable plan: either proven (certificate) or not found; never a plan that breaks a mandatory limit.</summary>
    static FamilyRun NoPlan(FactoryData f,PlantV2 g,JsonElement data,string strategy,ProvenanceSummary? prov,string why)
    {
        if(f.Finance is not null&&Liquidity.ObligationBound(f) is {} cert)
            return new(true,[],false,strategy,false,false,0,null,null,null,prov,"PROVEN: no plan can keep the cash reserve. "+cert.Explanation+
                ". Options that need a management decision: additional funding, a larger credit line, rescheduling commitments, or a lower reserve; the engine changes none of them."){ProvenInfeasible=true};
        var extra="";
        if(f.Finance is not null&&Liquidity.MinimumShortfall(data,5) is {} ms&&ms.Missing.Any(v=>v>0))
        {
            int worst=Array.IndexOf(ms.Missing,ms.Missing.Max());
            extra=$" The plan needing the least extra funding still misses the reserve by {ms.Missing.Max()} in period {worst} (per period: {string.Join(", ",ms.Missing)}); "+
                "options for management: that funding by then, a larger credit line, rescheduling commitments, or a lower reserve. The engine changes none of them and does not recommend that plan.";
        }
        if(extra.Length==0)extra=" No executable plan was found within the budget (this is not a proof). Options for management: more time, additional funding, a larger credit line, rescheduling commitments; the engine changes none of them.";
        return new(true,[],false,strategy,false,false,0,null,null,null,prov,why+extra);
    }

    public FamilyRun Run(JsonElement data,EnginePolicy pol,Selector sel,Action<string,string> artifact,ref Timer t)
    {
        var (g,f,errors,prov)=FactoryIntake.Admit(data);t.Validate=t.Lap();
        if(g is null||f is null)return FamilyRun.Rejected(errors);
        t.Select=t.Lap();
        var m0=g.BuildModel();t.Build=t.Lap();int threads=Math.Min(2,pol.Cores);
        if(f.Finance is not null&&Liquidity.ObligationBound(f) is not null){t.Verify=t.Lap();return NoPlan(f,g,data,"liquidity certificate",prov,"");}
        var candidates=new List<(string Name,long[] Plan)>{("departmental rule plan",g.WithDeviations(g.Baseline("siloed")))};
        if(f.Finance is not null)candidates.Add(("do-minimum plan (liquidity fallback)",Liquidity.DoMinimum(g)));
        foreach(var (n0,p0) in candidates){var a0=Accept(f,g,m0,p0,1);if(a0.Ok)Incumbent.Offer(n0,(long)a0.Obj.Floor(),PlanJson.Of(new{columns=p0}));}
        // (l,S) cut rounds on the LP (<= 30% of budget), then MIP on the tightened model
        var sw=Stopwatch.StartNew();double budget=pol.BudgetSeconds;
        while(sw.Elapsed.TotalSeconds<0.3*budget&&g.Cuts.Count<200_000)
        {
            var lp=HighsBridge.Solve(g.BuildModel(),true,budget,threads);if(lp.X is not {} x)break;
            var cuts=PlantCuts.Separate(g,x);if(cuts.Count==0)break;g.Cuts.AddRange(cuts);
        }
        var mc=g.BuildModel();
        // MIP start: the best candidate that is feasible for the (cut) model; HiGHS incumbents are journaled unverified
        var start=candidates.Select(c=>c.Plan).FirstOrDefault(p=>SparseVerifier.Check(mc,p,1).ExactFeasible);
        var left=Math.Max(1,budget-sw.Elapsed.TotalSeconds);
        var mip=HighsBridge.Solve(mc,false,left,threads,interruptAt:left,start:start,
            onIncumbent:Incumbent.Active?(obj,x)=>Incumbent.Offer("(l,S)-tightened MIP incumbent",(long)Math.Floor(obj),PlanJson.Of(new{columns=x.Select(v=>(long)Math.Round(v)).ToArray()})):null);
        t.Solve=t.Lap();
        if(mip.X is {} mx)candidates.Insert(0,("(l,S)-tightened MIP (HiGHS)",mx.Select(v=>(long)Math.Round(v)).ToArray()));
        (string Name,long[] Plan,Q Obj)? best=null;var why=new List<string>();
        foreach(var (name,plan) in candidates)
        {
            var a=Accept(f,g,m0,plan,threads);
            if(!a.Ok){why.Add($"{name}: {a.Why}");continue;}
            if(best is null||a.Obj<best.Value.Obj)best=(name,plan,a.Obj);
        }
        t.Verify=t.Lap();
        if(best is null&&f.Finance is not null&&Liquidity.MinimumShortfall(data,Math.Min(10,pol.BudgetSeconds)) is {} ms&&ms.Missing.All(v=>v==0))
        {   // the least-shortfall model found a plan needing no extra funding: a genuine candidate, same acceptance test
            var full=g.WithDeviations(ms.Plan);var a=Accept(f,g,m0,full,threads);
            if(a.Ok)best=("least-shortfall plan (liquid)",full,a.Obj);else why.Add("least-shortfall plan: "+a.Why);
        }
        if(best is null)return NoPlan(f,g,data,"(l,S)+MIP",prov,"no candidate passed exact and liquidity verification ("+string.Join("; ",why)+").");
        Incumbent.Offer(best.Value.Name+" (verified)",(long)best.Value.Obj.Floor(),PlanJson.Of(new{columns=best.Value.Plan}));
        var cutViol=PlantCuts.Violations(g,best.Value.Plan);
        long? bound=null;string? method=null;
        if(cutViol==0)
        {
            var lp=HighsBridge.Solve(mc,true,budget,threads);
            if(lp.RowDual is {} y&&SafeBound.Cleaned(mc,y).Bound is {} b)
            {
                bound=(long)b.Ceiling();method="safe bound on LP duals of the (l,S)-tightened model";
                Incumbent.OfferBound(method,bound.Value,PlanJson.Of(new{cuts=g.Cuts.Select(c=>new{cols=c.Cols,vals=c.Vals,upper=c.Upper}).ToArray(),duals=y}));
            }
        }
        t.Bound=t.Lap();
        var obj=best.Value.Obj;
        var cashNote=f.Finance is null?"":$"; liquidity verified independently in every period (reserve {f.Finance.Reserve})";
        artifact("plan.json",JsonSerializer.Serialize(new{best.Value.Name,departments=g.Breakdown(best.Value.Plan),columns=best.Value.Plan,
            cash=f.Finance is null?null:Liquidity.Check(f,g,best.Value.Plan).Balance.Select(q=>q.ToString()).ToArray()},Json.Options));
        return new(true,[],false,best.Value.Name,true,true,(long)obj.Floor(),bound,method,$"{g.P} products × {g.T} periods",prov,
            (cutViol==0?"":"a verified plan violated a cut: bound withheld")+cashNote){Candidate=PlanJson.Of(new{columns=best.Value.Plan})};
    }

    public FamilyRun RunFallback(JsonElement data,EnginePolicy pol,Action<string,string> artifact,ref Timer t)
    {
        var (g,f,errors,prov)=FactoryIntake.Admit(data);t.Validate=t.Lap();
        if(g is null||f is null)return FamilyRun.Rejected(errors);
        var m0=g.BuildModel();t.Build=t.Lap();
        // every fallback candidate must pass the same exact and liquidity checks: a fallback never relaxes a mandatory limit
        var cands=new List<(string,long[])>{("departmental rule plan",g.WithDeviations(g.Baseline("siloed")))};
        if(f.Finance is not null)cands.Add(("do-minimum plan (liquidity fallback)",Liquidity.DoMinimum(g)));
        t.Solve=t.Lap();var why=new List<string>();
        foreach(var (name,plan) in cands)
        {
            var a=Accept(f,g,m0,plan,1);
            if(!a.Ok){why.Add($"{name}: {a.Why}");continue;}
            t.Verify=t.Lap();
            artifact("plan.json",JsonSerializer.Serialize(new{name,columns=plan},Json.Options));
            return new(true,[],false,name,true,true,(long)a.Obj.Floor(),null,null,$"{g.P} products × {g.T} periods",prov,"fallback strategy"){Candidate=PlanJson.Of(new{columns=plan})};
        }
        t.Verify=t.Lap();
        return NoPlan(f,g,data,"fallback",prov,"no fallback plan passes the exact and liquidity checks ("+string.Join("; ",why)+").");
    }

    /// <summary>Re-check of a journaled factory bound: every cut must be a genuine (l,S) inequality for THESE data
    /// (columns, coefficients D(t,l) and right-hand side recomputed), then the exact safe bound is recomputed from the
    /// journaled duals on the rebuilt model; the value must not exceed it.</summary>
    public bool CheckBound(JsonElement data,string method,long value,JsonElement? cert)
    {
        if(method!="safe bound on LP duals of the (l,S)-tightened model"||cert is not {} c)return false;
        try
        {
            var (g,_,_,_)=FactoryIntake.Admit(data);if(g is null)return false;
            foreach(var cut in c.GetProperty("cuts").EnumerateArray())
            {
                var cols=cut.GetProperty("cols").Deserialize<int[]>()!;var vals=cut.GetProperty("vals").Deserialize<long[]>()!;var up=cut.GetProperty("upper").GetInt64();
                if(!IsLS(g,cols,vals,up))return false;
                g.Cuts.Add((cols,vals,up));
            }
            var y=c.GetProperty("duals").Deserialize<double[]>()!;var mc=g.BuildModel();
            if(y.Length!=mc.Rows)return false;
            return SafeBound.Cleaned(mc,y).Bound is {} b&&value<=(long)b.Ceiling();
        }
        catch(Exception ex) when(ex is JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException or ArgumentException){return false;}
    }
    static bool IsLS(PlantV2 g,int[] cols,long[] vals,long upper)
    {
        if(upper!=0||cols.Length!=vals.Length||cols.Length<2)return false;
        int fCol=cols[^1];int p=-1,l=-1;
        for(int pp=0;pp<g.P&&p<0;pp++)for(int ll=0;ll<g.T;ll++)if(g.F(pp,ll)==fCol){p=pp;l=ll;break;}
        if(p<0||vals[^1]!=-1)return false;
        var seen=new HashSet<int>();
        for(int i=0;i<cols.Length-1;i++)
        {
            int t=-1;for(int tt=0;tt<=l;tt++)if(g.X(p,tt)==cols[i]){t=tt;break;}
            if(t<0||vals[i]!=1||!seen.Add(t))return false;
            var d=PlantCuts.D(g,p,t,l);
            if(d>0){i++;if(i>=cols.Length-1||cols[i]!=g.Y(p,t)||vals[i]!=-d)return false;}
        }
        return seen.Count>0;
    }

    public PlanCheck CheckPlan(JsonElement data,JsonElement plan)=>PlanJson.Guard(()=>
    {
        var (g,f,errors,_)=FactoryIntake.Admit(data);if(g is null||f is null)return new(false,0,"data rejected: "+string.Join("; ",errors));
        var m0=g.BuildModel();var x=PlanJson.Get<long[]>(plan,"columns");
        var a=Accept(f,g,m0,x,1);return a.Ok?new(true,(long)a.Obj.Floor(),"exactly feasible on the original model"+(f.Finance is null?"":" and liquid in every period")):new(false,0,a.Why);
    });
}

sealed class FlowShopHandler:IRecoverableHandler
{
    public sealed record Data(int Jobs,int Machines,long[][] P);
    public string Family=>"flowshop";
    static FlowShop? Load(JsonElement data,List<string> err)
    {
        Data? d;try{d=data.Deserialize<Data>(Json.Options);}catch(JsonException ex){err.Add(ex.Message);return null;}
        if(d is null||d.Jobs is <1 or >500||d.Machines is <1 or >100)err.Add("jobs 1..500 and machines 1..100");
        else if(d.P is null||d.P.Length!=d.Machines||d.P.Any(r=>r is null||r.Length!=d.Jobs||r.Any(v=>v is <0 or >100_000)))err.Add("p must be machines × jobs with 0..100000");
        if(err.Count>0)return null;
        return new FlowShop{Name="request",Jobs=d!.Jobs,Machines=d.Machines,P=d.P!.Select(r=>r.Select(v=>(int)v).ToArray()).ToArray()};
    }
    public FamilyRun Run(JsonElement data,EnginePolicy pol,Selector sel,Action<string,string> artifact,ref Timer t)
    {
        var err=new List<string>();var f=Load(data,err);t.Validate=t.Lap();if(f is null)return FamilyRun.Rejected(err);
        var plan=sel.Decide(new ProblemFeatures("flowshop",$"{f.Jobs}x{f.Machines}",f.Jobs*f.Machines,0,f.Jobs*f.Machines,1,false,pol.BudgetSeconds,pol.Cores,pol.RequiredEvidence));
        t.Select=t.Lap();t.Build=t.Lap();
        var igShare=pol.RequiredEvidence==RequiredEvidence.ProvenOptimal?0.3:1.0;
        var ig=FlowShopSearch.IteratedGreedy(f,TimeSpan.FromSeconds(pol.BudgetSeconds*igShare),1,
            onImproved:Incumbent.Active?(p,c)=>Incumbent.Offer("iterated greedy",c,PlanJson.Of(new{sequence=p.ToArray()})):null);
        long lb=FlowShopVerifier.LowerBound(f);string method="two-machine bound";
        int[] perm=ig.Permutation;long mk=ig.Makespan;
        Incumbent.Offer("iterated greedy (final)",mk,PlanJson.Of(new{sequence=perm}));
        if(mk>lb&&pol.RequiredEvidence==RequiredEvidence.ProvenOptimal)
        {
            var bb=FlowShopBnB.Solve(f,perm,mk,TimeSpan.FromSeconds(pol.BudgetSeconds*(1-igShare)));perm=bb.Permutation;mk=bb.Best;
            if(bb.Proven){lb=mk;method="exhaustive branch and bound";}else lb=Math.Max(lb,bb.RootBound);
        }
        t.Solve=t.Lap();
        var v=FlowShopVerifier.Check(f,perm,mk);t.Verify=t.Lap();t.Bound=t.Lap();
        if(method=="two-machine bound")Incumbent.OfferBound(method,lb,null);   // B&B proofs are not journaled (not re-checkable cheaply)
        artifact("plan.json",JsonSerializer.Serialize(new{sequence=perm,makespan=v.Makespan},Json.Options));
        return new(true,[],false,plan.Steps.FirstOrDefault()?.Strategy??"neh+iterated-greedy",true,v.Valid,v.Makespan,lb,method,$"{f.Jobs} jobs × {f.Machines} machines",null,v.Detail)
            {Candidate=PlanJson.Of(new{sequence=perm})};
    }
    public FamilyRun RunFallback(JsonElement data,EnginePolicy pol,Action<string,string> artifact,ref Timer t)
    {
        var err=new List<string>();var f=Load(data,err);t.Validate=t.Lap();if(f is null)return FamilyRun.Rejected(err);
        var perm=FlowShopSearch.Neh(f);t.Solve=t.Lap();var v=FlowShopVerifier.Check(f,perm);t.Verify=t.Lap();
        var lb=FlowShopVerifier.LowerBound(f);t.Bound=t.Lap();
        artifact("plan.json",JsonSerializer.Serialize(new{sequence=perm,makespan=v.Makespan},Json.Options));
        return new(true,[],false,"neh",true,v.Valid,v.Makespan,lb,"two-machine bound",$"{f.Jobs} jobs × {f.Machines} machines",null,v.Detail){Candidate=PlanJson.Of(new{sequence=perm})};
    }
    public bool CheckBound(JsonElement data,string method,long value,JsonElement? cert)
    {var f=Load(data,[]);return f is not null&&method=="two-machine bound"&&value<=FlowShopVerifier.LowerBound(f);}
    public PlanCheck CheckPlan(JsonElement data,JsonElement plan)=>PlanJson.Guard(()=>
    {
        var err=new List<string>();var f=Load(data,err);if(f is null)return new(false,0,"data rejected");
        var v=FlowShopVerifier.Check(f,PlanJson.Get<int[]>(plan,"sequence"));return new(v.Valid,v.Makespan,v.Detail);
    });
}

sealed class VrptwHandler:IRecoverableHandler
{
    public sealed record Customer(int Id,int X,int Y,int Demand,long Ready,long Due,long Service);
    /// <summary>Times and coordinates in the caller's units; the engine works in tenths (distance = floor(10 · euclid),
    /// times × 10) so that travel times and windows stay in the same integral unit.</summary>
    public sealed record Data(int Vehicles,int Capacity,IReadOnlyList<Customer> Nodes);
    public string Family=>"vrptw";
    static Vrptw? Load(JsonElement data,List<string> err)
    {
        Data? d;try{d=data.Deserialize<Data>(Json.Options);}catch(JsonException ex){err.Add(ex.Message);return null;}
        if(d is null||d.Nodes is null||d.Nodes.Count is <2 or >127)err.Add("1..126 customers plus depot (id 0) are supported");
        else
        {
            if(d.Nodes.Any(n=>n is null)){err.Add("null node");return null;}
            if(d.Nodes.Select((n,i)=>n.Id!=i).Any(b=>b))err.Add("node ids must be 0..n consecutive, depot first");
            if(d.Vehicles<1||d.Capacity<1)err.Add("vehicles and capacity must be positive");
            if(d.Nodes.Any(n=>n.Demand<0||n.Ready<0||n.Due<n.Ready||n.Service<0||Math.Abs(n.X)>100_000||Math.Abs(n.Y)>100_000||n.Due>100_000_000||n.Service>100_000_000))
                err.Add("demand, windows and service must be non-negative and ready <= due <= 1e8; |coordinates| <= 100000");
            if(d.Nodes.Skip(1).Any(n=>n.Demand>d.Capacity))err.Add("a customer demand exceeds vehicle capacity (no feasible plan can exist)");
        }
        if(err.Count>0)return null;
        var nodes=d!.Nodes!;
        return new Vrptw{Name="request",Vehicles=d.Vehicles,Capacity=d.Capacity,X=nodes.Select(n=>n.X).ToArray(),Y=nodes.Select(n=>n.Y).ToArray(),
            Demand=nodes.Select(n=>n.Demand).ToArray(),Ready=nodes.Select(n=>n.Ready*10).ToArray(),Due=nodes.Select(n=>n.Due*10).ToArray(),Service=nodes.Select(n=>n.Service*10).ToArray()};
    }
    public FamilyRun Run(JsonElement data,EnginePolicy pol,Selector sel,Action<string,string> artifact,ref Timer t)
    {
        var err=new List<string>();var p=Load(data,err);t.Validate=t.Lap();if(p is null)return FamilyRun.Rejected(err);
        t.Select=t.Lap();t.Build=t.Lap();
        var a=VrptwAlns.Solve(p,TimeSpan.FromSeconds(pol.BudgetSeconds*0.5),1,
            onImproved:Incumbent.Active?(r,c)=>Incumbent.Offer("alns",c,PlanJson.Of(new{routes=r.Select(x=>x.ToArray()).ToArray()})):null);
        t.Solve=t.Lap();
        if(a.Routes is null)return new(true,[],false,"alns",false,false,0,null,null,null,null,"no complete route set found");
        var v=VrptwVerifier.Check(p,a.Routes,a.Distance);t.Verify=t.Lap();
        if(v.Valid)Incumbent.Offer("alns (verified)",v.Distance,PlanJson.Of(new{routes=a.Routes}));
        long? lb=null;string? method=null;
        var r=VrptwBound.Solve(p,a.Routes.Select(x=>(IReadOnlyList<int>)x),TimeSpan.FromSeconds(pol.BudgetSeconds*0.5));
        if(r.Cert is {} c)
        {
            var chk=VrptwBoundChecker.Check(p,c,TimeSpan.FromSeconds(Math.Max(30,pol.BudgetSeconds)));
            artifact("bound-certificate.json",JsonSerializer.Serialize(new{c.PiScaled,scale=VrptwBound.Scale,c.K,c.MinReducedCostScaled,c.BoundCeil,c.NgSize,checker=chk},Json.Options));
            if(chk.Valid&&c.BoundCeil<=v.Distance)
            {
                lb=c.BoundCeil;method="ng-route Lasdon bound (independently re-priced)";
                Incumbent.OfferBound(method,c.BoundCeil,PlanJson.Of(new{piScaled=c.PiScaled,k=c.K,minReducedCostScaled=c.MinReducedCostScaled,ngSize=c.NgSize}));
            }
        }
        t.Bound=t.Lap();
        artifact("plan.json",JsonSerializer.Serialize(new{routes=a.Routes,distanceTimes10=v.Distance},Json.Options));
        return new(true,[],false,"alns",true,v.Valid,v.Distance,lb,method,$"{p.Nodes-1} customers, {v.Routes} routes",null,v.Detail){Candidate=PlanJson.Of(new{routes=a.Routes})};
    }
    public FamilyRun RunFallback(JsonElement data,EnginePolicy pol,Action<string,string> artifact,ref Timer t)
    {
        var err=new List<string>();var p=Load(data,err);t.Validate=t.Lap();if(p is null)return FamilyRun.Rejected(err);
        var a=VrptwAlns.Solve(p,TimeSpan.FromSeconds(pol.BudgetSeconds),1);t.Solve=t.Lap();
        if(a.Routes is null)return new(true,[],false,"alns (short)",false,false,0,null,null,null,null,"no complete route set found");
        var v=VrptwVerifier.Check(p,a.Routes,a.Distance);t.Verify=t.Lap();
        artifact("plan.json",JsonSerializer.Serialize(new{routes=a.Routes,distanceTimes10=v.Distance},Json.Options));
        return new(true,[],false,"alns (short)",true,v.Valid,v.Distance,null,null,$"{p.Nodes-1} customers, {v.Routes} routes",null,v.Detail){Candidate=PlanJson.Of(new{routes=a.Routes})};
    }
    /// <summary>The certificate (duals, K, min reduced cost) is rebuilt from its raw numbers (the bound value is recomputed,
    /// not trusted) and re-priced by the independent checker.</summary>
    public bool CheckBound(JsonElement data,string method,long value,JsonElement? cert)
    {
        if(method!="ng-route Lasdon bound (independently re-priced)"||cert is not {} c)return false;
        try
        {
            var p=Load(data,[]);if(p is null)return false;
            var cc=VrptwBound.MakeCert(c.GetProperty("piScaled").Deserialize<long[]>()!,c.GetProperty("k").GetInt32(),c.GetProperty("minReducedCostScaled").GetInt64(),c.GetProperty("ngSize").GetInt32());
            return value<=cc.BoundCeil&&VrptwBoundChecker.Check(p,cc,TimeSpan.FromSeconds(60)).Valid;
        }
        catch(Exception ex) when(ex is JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException or ArgumentException){return false;}
    }
    public PlanCheck CheckPlan(JsonElement data,JsonElement plan)=>PlanJson.Guard(()=>
    {
        var err=new List<string>();var p=Load(data,err);if(p is null)return new(false,0,"data rejected");
        var routes=PlanJson.Get<int[][]>(plan,"routes");if(routes.Any(r=>r is null))return new(false,0,"null route");
        var v=VrptwVerifier.Check(p,routes.Select(r=>(IReadOnlyList<int>)r).ToList());return new(v.Valid,v.Distance,v.Detail);
    });
}

sealed class LotSizingHandler:IRecoverableHandler
{
    public sealed record Data(int Products,int Periods,int Resources,long[][] Demand,long[][] UnitCost,long[][] Holding,long[][] SetupCost,long[][] Usage,long[][] SetupUsage,long[][] Capacity);
    public string Family=>"lot-sizing";
    static LotSizingData? Load(JsonElement data,List<string> err,out string? outOfScope)
    {
        outOfScope=null;
        Data? d;try{d=data.Deserialize<Data>(Json.Options);}catch(JsonException ex){err.Add(ex.Message);return null;}
        bool Shape(long[][]? a,int r,int c,string n){if(a is null||a.Length!=r||a.Any(x=>x is null||x.Length!=c||x.Any(v=>v is <0 or >1_000_000))){err.Add($"{n} must be {r}×{c} with 0..1e6");return false;}return true;}
        if(d is null||d.Products is <1 or >1_000_000||d.Periods is <1 or >100||d.Resources is <1 or >10)err.Add("products 1..1e6, periods 1..100, resources 1..10");
        else{Shape(d.Demand,d.Products,d.Periods,"demand");Shape(d.UnitCost,d.Products,d.Periods,"unitCost");Shape(d.Holding,d.Products,d.Periods,"holding");Shape(d.SetupCost,d.Products,d.Periods,"setupCost");
             Shape(d.Usage,d.Products,d.Resources,"usage");Shape(d.SetupUsage,d.Products,d.Resources,"setupUsage");Shape(d.Capacity,d.Resources,d.Periods,"capacity");}
        if(err.Count>0)return null;
        long[,] M2(long[][] a){var r=new long[a.Length,a[0].Length];for(int i=0;i<a.Length;i++)for(int j=0;j<a[0].Length;j++)r[i,j]=a[i][j];return r;}
        var m=new LotSizingData{P=d!.Products,T=d.Periods,R=d.Resources,D=M2(d.Demand),Unit=M2(d.UnitCost),Hold=M2(d.Holding),Setup=M2(d.SetupCost),A=M2(d.Usage),B=M2(d.SetupUsage),Cap=M2(d.Capacity)};
        for(int p=0;p<m.P;p++){long s=0;for(int tt=0;tt<m.T;tt++)s+=m.D[p,tt];if(s>=LotSizingData.M){outOfScope="cumulative demand per product must stay below 10000 for the certified Wagner-Whitin route";break;}}
        return m;
    }
    public FamilyRun Run(JsonElement data,EnginePolicy pol,Selector sel,Action<string,string> artifact,ref Timer t)=>Go(data,pol,artifact,ref t,200);
    public FamilyRun RunFallback(JsonElement data,EnginePolicy pol,Action<string,string> artifact,ref Timer t)=>Go(data,pol,artifact,ref t,10);
    FamilyRun Go(JsonElement data,EnginePolicy pol,Action<string,string> artifact,ref Timer t,int iterations)
    {
        var err=new List<string>();var m=Load(data,err,out var oos);t.Validate=t.Lap();if(m is null)return FamilyRun.Rejected(err);
        if(oos is not null)return new(true,[],true,null,false,false,0,null,null,null,null,oos);
        t.Select=t.Lap();var sm=m.BuildModel();t.Build=t.Lap();
        var r=LagrangianLotSizing.Run(m,iterations,Math.Min(2,pol.Cores));t.Solve=t.Lap();
        var x=m.Assignment(r.BestPlan);var c=SparseVerifier.Check(sm,x,Math.Min(2,pol.Cores));t.Verify=t.Lap();
        if(c.ExactFeasible)Incumbent.Offer($"lagrangian ({iterations} iterations)",(long)c.Objective.Floor(),PlanJson.Of(new{columns=x}));
        long? lb=r.CertificateValid?(long)Q.Of(r.CertifiedBoundNumerator,r.Denominator).Ceiling():null;t.Bound=t.Lap();
        if(lb is {} lbv&&r.Lambda is {} lam)   // phase 9: the multipliers are the certificate (re-checked after a crash)
            Incumbent.OfferBound("Lagrangian bound with checked shortest-path potentials",lbv,PlanJson.Of(new{denominator=r.Denominator,
                lambda=Enumerable.Range(0,lam.GetLength(0)).Select(k=>Enumerable.Range(0,lam.GetLength(1)).Select(tt=>lam[k,tt]).ToArray()).ToArray()}));
        return new(true,[],false,$"lagrangian (Wagner-Whitin, certified potentials, {iterations} iterations)",true,c.ExactFeasible,(long)c.Objective.Floor(),lb,lb is null?null:"Lagrangian bound with checked shortest-path potentials",
            $"{m.P} products × {m.T} periods × {m.R} resources",null,c.ExactFeasible?"ok":"plan failed exact verification"){Candidate=PlanJson.Of(new{columns=x})};
    }
    /// <summary>Re-check of a journaled Lagrangian bound: the subproblems are re-solved exactly for the journaled
    /// multipliers (each certified by potentials); the value must not exceed the recomputed bound.</summary>
    public bool CheckBound(JsonElement data,string method,long value,JsonElement? cert)
    {
        if(method!="Lagrangian bound with checked shortest-path potentials"||cert is not {} c)return false;
        try
        {
            var m=Load(data,[],out var oos);if(m is null||oos is not null)return false;
            var den=c.GetProperty("denominator").GetInt64();var rows=c.GetProperty("lambda").Deserialize<long[][]>()!;
            if(rows.Length!=m.R||rows.Any(r=>r is null||r.Length!=m.T))return false;
            var lam=new long[m.R,m.T];for(int k=0;k<m.R;k++)for(int tt=0;tt<m.T;tt++)lam[k,tt]=rows[k][tt];
            return WowDi.Research.Decomposition.LagrangianLotSizing.BoundFromMultipliers(m,lam,den) is {} num&&value<=(long)Q.Of(num,den).Ceiling();
        }
        catch(Exception ex) when(ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException){return false;}
    }
    public PlanCheck CheckPlan(JsonElement data,JsonElement plan)=>PlanJson.Guard(()=>
    {
        var err=new List<string>();var m=Load(data,err,out _);if(m is null)return new(false,0,"data rejected");
        var sm=m.BuildModel();var x=PlanJson.Get<long[]>(plan,"columns");
        if(x.Length!=sm.Columns)return new(false,0,$"plan has {x.Length} columns, model has {sm.Columns}");
        var c=SparseVerifier.Check(sm,x,1);return c.ExactFeasible?new(true,(long)c.Objective.Floor(),"exactly feasible"):new(false,0,"not exactly feasible");
    });
}

public sealed class JobShopHandler:IRecoverableHandler
{
    public sealed record Data(int Jobs,int Machines,int[][] Route,int[][] Duration);
    public string Family=>"jobshop";
    static JobShop? Load(JsonElement data,List<string> err)
    {
        Data? d;try{d=data.Deserialize<Data>(Json.Options);}catch(JsonException ex){err.Add(ex.Message);return null;}
        if(d is null||d.Jobs is <1 or >200||d.Machines is <1 or >100)err.Add("jobs 1..200 and machines 1..100");
        else if(d.Route is null||d.Duration is null||d.Route.Length!=d.Jobs||d.Duration.Length!=d.Jobs)err.Add("route and duration need one row per job");
        else for(int j=0;j<d.Jobs;j++)
        {
            if(d.Route[j] is null||d.Duration[j] is null||d.Route[j].Length!=d.Machines||d.Duration[j].Length!=d.Machines){err.Add($"job {j}: one operation per machine");continue;}
            if(d.Route[j].OrderBy(x=>x).Where((x,i)=>x!=i).Any())err.Add($"job {j}: route must visit every machine exactly once");
            if(d.Duration[j].Any(x=>x is <0 or >100_000))err.Add($"job {j}: durations must be 0..100000");
        }
        return err.Count>0?null:new JobShop{Name="request",Jobs=d!.Jobs,Machines=d.Machines,Route=d.Route!,Dur=d.Duration!};
    }
    public FamilyRun Run(JsonElement data,EnginePolicy pol,Selector sel,Action<string,string> artifact,ref Timer t)
    {
        var err=new List<string>();var js=Load(data,err);t.Validate=t.Lap();if(js is null)return FamilyRun.Rejected(err);
        var plan=sel.Decide(new ProblemFeatures("jobshop",$"{js.Jobs}x{js.Machines}",js.Jobs*js.Machines,0,js.Jobs*js.Machines,1,false,pol.BudgetSeconds,pol.Cores,pol.RequiredEvidence));
        t.Select=t.Lap();t.Build=t.Lap();
        if(plan.Abstain)return new(true,[],true,null,false,false,0,null,null,null,null,plan.Reason);
        var rule=JobShopSolvers.Dispatch(js);Incumbent.Offer("dispatch rule",rule.Makespan!.Value,PlanJson.Of(new{start=rule.Start}));
        var c=JobShopSolvers.CpSat(js,pol.BudgetSeconds,Math.Min(pol.Cores,8),
            onSolution:Incumbent.Active?(s,mk)=>Incumbent.Offer("cp-sat incumbent",mk,PlanJson.Of(new{start=s})):null);
        t.Solve=t.Lap();
        var (start,strat,claim)=c.Start is null||c.Makespan>rule.Makespan?(rule.Start!,"dispatch rule (better verified candidate)",rule.Status):(c.Start,"cp-sat",c.Status);
        var v=JobShopVerifier.Check(js,start,null);t.Verify=t.Lap();var lb=JobShopVerifier.LowerBound(js);t.Bound=t.Lap();
        Incumbent.OfferBound("one-machine preemptive bound",lb,null);
        artifact("plan.json",JsonSerializer.Serialize(new{start,makespan=v.Makespan,engineClaim=claim},Json.Options));
        return new(true,[],false,strat,true,v.Valid,v.Makespan,lb,"one-machine preemptive bound",$"{js.Jobs} jobs x {js.Machines} machines",null,v.Detail){Candidate=PlanJson.Of(new{start})};
    }
    public FamilyRun RunFallback(JsonElement data,EnginePolicy pol,Action<string,string> artifact,ref Timer t)
    {
        var err=new List<string>();var js=Load(data,err);t.Validate=t.Lap();if(js is null)return FamilyRun.Rejected(err);
        var rule=JobShopSolvers.Dispatch(js);t.Solve=t.Lap();var v=JobShopVerifier.Check(js,rule.Start!);t.Verify=t.Lap();var lb=JobShopVerifier.LowerBound(js);t.Bound=t.Lap();
        artifact("plan.json",JsonSerializer.Serialize(new{start=rule.Start,makespan=v.Makespan},Json.Options));
        return new(true,[],false,"dispatch rule",true,v.Valid,v.Makespan,lb,"one-machine preemptive bound",$"{js.Jobs} jobs x {js.Machines} machines",null,v.Detail){Candidate=PlanJson.Of(new{start=rule.Start})};
    }
    public bool CheckBound(JsonElement data,string method,long value,JsonElement? cert)
    {var js=Load(data,[]);return js is not null&&method=="one-machine preemptive bound"&&value<=JobShopVerifier.LowerBound(js);}
    public PlanCheck CheckPlan(JsonElement data,JsonElement plan)=>PlanJson.Guard(()=>
    {
        var err=new List<string>();var js=Load(data,err);if(js is null)return new(false,0,"data rejected");
        var v=JobShopVerifier.Check(js,PlanJson.Get<long[][]>(plan,"start"));return new(v.Valid,v.Makespan,v.Detail);
    });
}

public sealed class RosterHandler:IRecoverableHandler
{
    public sealed record Data(int Employees,int Days,int Shifts,int[][] Need,long[][][] Cost,bool[][] Unavailable,int MaxDays,long ShortagePenalty);
    public string Family=>"roster";
    static Roster? Load(JsonElement data,List<string> err)
    {
        Data? d;try{d=data.Deserialize<Data>(Json.Options);}catch(JsonException ex){err.Add(ex.Message);return null;}
        if(d is null||d.Employees is <1 or >2000||d.Days is <1 or >366||d.Shifts is <1 or >6)err.Add("employees 1..2000, days 1..366, shifts 1..6");
        else
        {
            if(d.Need is null||d.Need.Length!=d.Days||d.Need.Any(r=>r is null||r.Length!=d.Shifts||r.Any(x=>x is <0 or >100_000)))err.Add("need must be days x shifts, 0..100000");
            if(d.Cost is null||d.Cost.Length!=d.Employees||d.Cost.Any(e=>e is null||e.Length!=d.Days||e.Any(r=>r is null||r.Length!=d.Shifts||r.Any(x=>x is <0 or >1_000_000))))err.Add("cost must be employees x days x shifts, 0..1e6");
            if(d.Unavailable is null||d.Unavailable.Length!=d.Employees||d.Unavailable.Any(r=>r is null||r.Length!=d.Days))err.Add("unavailable must be employees x days");
            if(d.MaxDays<0||d.ShortagePenalty is <0 or >100_000_000)err.Add("maxDays >= 0 and shortagePenalty 0..1e8 (explicit: no default is assumed)");
        }
        if(err.Count>0)return null;
        return new Roster{Name="request",E=d!.Employees,D=d.Days,S=d.Shifts,Need=To2(d.Need!),Cost=To3(d.Cost!),Unavailable=To2b(d.Unavailable!),MaxDays=d.MaxDays,ShortagePenalty=d.ShortagePenalty};
        static int[,] To2(int[][] a){var m=new int[a.Length,a[0].Length];for(int i=0;i<a.Length;i++)for(int j=0;j<a[0].Length;j++)m[i,j]=a[i][j];return m;}
        static bool[,] To2b(bool[][] a){var m=new bool[a.Length,a[0].Length];for(int i=0;i<a.Length;i++)for(int j=0;j<a[0].Length;j++)m[i,j]=a[i][j];return m;}
        static long[,,] To3(long[][][] a){var m=new long[a.Length,a[0].Length,a[0][0].Length];for(int i=0;i<a.Length;i++)for(int j=0;j<a[0].Length;j++)for(int k=0;k<a[0][0].Length;k++)m[i,j,k]=a[i][j][k];return m;}
    }
    public FamilyRun Run(JsonElement data,EnginePolicy pol,Selector sel,Action<string,string> artifact,ref Timer t)
    {
        var err=new List<string>();var r=Load(data,err);t.Validate=t.Lap();if(r is null)return FamilyRun.Rejected(err);
        t.Select=t.Lap();t.Build=t.Lap();
        var g=RosterSolvers.Greedy(r);Incumbent.Offer("greedy",g.Cost!.Value,PlanJson.Of(new{assignment=g.Assign}));
        var c=RosterSolvers.CpSat(r,pol.BudgetSeconds,Math.Min(pol.Cores,8),
            onSolution:Incumbent.Active?(a,cost)=>Incumbent.Offer("cp-sat incumbent",cost,PlanJson.Of(new{assignment=a})):null);
        t.Solve=t.Lap();
        int[][]? a=c.Assign;string strat="cp-sat";
        if(a is null||RosterVerifier.Check(r,g.Assign!).Cost<RosterVerifier.Check(r,a).Cost){a=g.Assign;strat="greedy (better verified candidate)";}
        var v=RosterVerifier.Check(r,a!);t.Verify=t.Lap();
        var lp=RosterBound.Certify(r);long lb=Math.Max(RosterVerifier.LowerBound(r),lp.Bound??long.MinValue);t.Bound=t.Lap();
        Incumbent.OfferBound(lp.Bound is null?"coverage relaxation":"exact LP safe bound",lb,null);
        artifact("plan.json",JsonSerializer.Serialize(new{assignment=a,cost=v.Cost,shortage=v.Shortage},Json.Options));
        return new(true,[],false,strat,true,v.Valid,v.Cost,lb,lp.Bound is null?"coverage relaxation":"exact LP safe bound",$"{r.E} employees x {r.D} days",null,v.Detail){Candidate=PlanJson.Of(new{assignment=a})};
    }
    public FamilyRun RunFallback(JsonElement data,EnginePolicy pol,Action<string,string> artifact,ref Timer t)
    {
        var err=new List<string>();var r=Load(data,err);t.Validate=t.Lap();if(r is null)return FamilyRun.Rejected(err);
        var g=RosterSolvers.Greedy(r);t.Solve=t.Lap();var v=RosterVerifier.Check(r,g.Assign!);t.Verify=t.Lap();var lb=RosterVerifier.LowerBound(r);t.Bound=t.Lap();
        artifact("plan.json",JsonSerializer.Serialize(new{assignment=g.Assign,cost=v.Cost,shortage=v.Shortage},Json.Options));
        return new(true,[],false,"greedy",true,v.Valid,v.Cost,lb,"coverage relaxation",$"{r.E} employees x {r.D} days",null,v.Detail){Candidate=PlanJson.Of(new{assignment=g.Assign})};
    }
    /// <summary>Coverage bound recomputed; the exact LP safe bound recomputed in exact arithmetic by the supervisor.</summary>
    public bool CheckBound(JsonElement data,string method,long value,JsonElement? cert)
    {
        var r=Load(data,[]);if(r is null)return false;
        return method switch
        {
            "coverage relaxation"=>value<=RosterVerifier.LowerBound(r),
            "exact LP safe bound"=>value<=Math.Max(RosterVerifier.LowerBound(r),RosterBound.Certify(r).Bound??long.MinValue),
            _=>false,
        };
    }
    public PlanCheck CheckPlan(JsonElement data,JsonElement plan)=>PlanJson.Guard(()=>
    {
        var err=new List<string>();var r=Load(data,err);if(r is null)return new(false,0,"data rejected");
        var v=RosterVerifier.Check(r,PlanJson.Get<int[][]>(plan,"assignment"));return new(v.Valid,v.Cost,v.Detail);
    });
}

/// <summary>Flexible job shop with alternative machines, sequence-dependent setups, downtime, operators, release/due
/// dates and priorities. Objective chosen by the request (makespan | weighted-tardiness), never by the engine.</summary>
public sealed class FlexibleJobShopHandler:IRecoverableHandler
{
    public sealed record Alternative(int Machine,int Duration,int Cost,int Operators);
    public sealed record Downtime(int Machine,int Start,int End);
    /// <summary>Management's weights / limits (never chosen by the engine). Objective "weighted" requires weights.</summary>
    public sealed record ObjectiveWeights(long Makespan,long WeightedTardiness,long Cost);
    public sealed record ObjectiveLimits(long? Makespan,long? WeightedTardiness,long? Cost);
    public sealed record Data(int Machines,Alternative[][][] Operations,int[] Release,int[] Due,int[] Weight,int[] Family,int[][][]? Setup,
        Downtime[] Downtime,int? OperatorCapacity,string Objective,ObjectiveWeights? Weights=null,ObjectiveLimits? Limits=null);
    public string Family=>"flexible-jobshop";
    static Fjsp? Load(JsonElement data,List<string> err)
    {
        Data? d;try{d=data.Deserialize<Data>(Json.Options);}catch(JsonException ex){err.Add(ex.Message);return null;}
        if(d is null||d.Machines is <1 or >200||d.Operations is null||d.Operations.Length is <1 or >500){err.Add("machines 1..200 and jobs 1..500 required");return null;}
        int n=d.Operations.Length;
        if(d.Objective is not ("makespan" or "weighted-tardiness" or "weighted"))err.Add("objective must be stated explicitly: makespan | weighted-tardiness | weighted (with weights)");
        if(d.Objective=="weighted"&&(d.Weights is not {} w||w.Makespan<0||w.WeightedTardiness<0||w.Cost<0||w.Makespan+w.WeightedTardiness+w.Cost==0||w.Makespan>1000||w.WeightedTardiness>1000||w.Cost>1000))
            err.Add("objective 'weighted' needs management weights for makespan, weightedTardiness and cost (0..1000, not all zero); the engine does not choose priorities");
        if(d.Objective!="weighted"&&d.Weights is not null)err.Add("weights given but objective is not 'weighted' (contradiction)");
        if(d.Limits is {} lim&&(lim.Makespan<0||lim.WeightedTardiness<0||lim.Cost<0))err.Add("limits must be >= 0");
        for(int j=0;j<n;j++)
        {
            if(d.Operations[j] is not {Length:>=1 and <=100} ops){err.Add($"job {j}: 1..100 operations");continue;}
            for(int k=0;k<ops.Length;k++)
            {
                if(ops[k] is not {Length:>=1} alts){err.Add($"job {j} op {k}: at least one eligible machine");continue;}
                if(alts.Any(a=>a is null||a.Machine<0||a.Machine>=d.Machines||a.Duration is <0 or >1_000_000||a.Cost is <0 or >1_000_000||a.Operators<0))err.Add($"job {j} op {k}: machine/duration/cost/operators out of range");
                else if(alts.Select(a=>a.Machine).Distinct().Count()!=alts.Length)err.Add($"job {j} op {k}: duplicate machine alternative (contradictory durations)");
            }
        }
        bool Vec(int[]? a,string name,int lo,int hi){if(a is null||a.Length!=n||a.Any(v=>v<lo||v>hi)){err.Add($"{name} must have one value per job in {lo}..{hi}");return false;}return true;}
        Vec(d.Release,"release",0,100_000_000);Vec(d.Due,"due",0,100_000_000);Vec(d.Weight,"weight",1,1000);
        if(Vec(d.Family,"family",0,99))
        {
            int fams=d.Family.Max()+1;
            if(d.Setup is not null&&(d.Setup.Length!=d.Machines||d.Setup.Any(m=>m is null||m.Length<fams||m.Any(r=>r is null||r.Length<fams||r.Any(v=>v is <0 or >1_000_000)))))
                err.Add("setup must be machines × families × families, 0..1e6");
        }
        if(d.Downtime is null||d.Downtime.Any(x=>x is null||x.Machine<0||x.Machine>=d.Machines||x.Start<0||x.End<=x.Start))err.Add("downtime entries need a valid machine and start < end");
        if(d.OperatorCapacity is <0)err.Add("operatorCapacity must be >= 0 (omit it when operators are not limited)");
        if(err.Count>0)return null;
        return new Fjsp{Name="request",Machines=d.Machines,Ops=d.Operations.Select(o=>o.Select(a=>a.Select(x=>new Fjsp.Alt(x.Machine,x.Duration,x.Cost,x.Operators)).ToArray()).ToArray()).ToArray(),
            Release=d.Release,Due=d.Due,Weight=d.Weight,Family=d.Family,Setup=d.Setup,Downtime=d.Downtime!.Select(x=>(x.Machine,x.Start,x.End)).ToArray(),
            OperatorCapacity=d.OperatorCapacity??int.MaxValue,WeightedTardiness=d.Objective=="weighted-tardiness",
            Weights=d.Weights is {} ww?(ww.Makespan,ww.WeightedTardiness,ww.Cost):null,CapMakespan=d.Limits?.Makespan,CapTardiness=d.Limits?.WeightedTardiness,CapCost=d.Limits?.Cost};
    }
    static JsonElement Cand(FjspSchedule s)=>PlanJson.Of(new{choice=s.Choice,start=s.Start});
    public FamilyRun Run(JsonElement data,EnginePolicy pol,Selector sel,Action<string,string> artifact,ref Timer t)
    {
        var err=new List<string>();var f=Load(data,err);t.Validate=t.Lap();if(f is null)return FamilyRun.Rejected(err);
        t.Select=t.Lap();
        var rule=FjspSolvers.Dispatch(f);t.Build=t.Lap();
        var rv=FjspVerifier.Check(f,rule.Schedule!);if(rv.Valid)Incumbent.Offer("dispatch rule (ECT)",FjspVerifier.Objective(f,rv),Cand(rule.Schedule!));
        var c=FjspSolvers.CpSat(f,pol.BudgetSeconds,Math.Min(pol.Cores,8),hint:rule.Schedule,
            onSolution:Incumbent.Active?(s,o)=>Incumbent.Offer("cp-sat incumbent",o,Cand(s)):null);
        t.Solve=t.Lap();
        var cv=c.Schedule is null?null:FjspVerifier.Check(f,c.Schedule);
        var (sch,v,strat)=cv is {Valid:true}&&(!rv.Valid||FjspVerifier.Objective(f,cv)<=FjspVerifier.Objective(f,rv))?(c.Schedule!,cv,"cp-sat (warm-started by the rule)"):(rule.Schedule!,rv,"dispatch rule (better verified candidate)");
        t.Verify=t.Lap();var lb=FjspVerifier.LowerBound(f);t.Bound=t.Lap();
        if(v.Valid)Incumbent.OfferBound(f.WeightedTardiness?"release/work tardiness bound":"job and workload bound",lb,null);
        if(!v.Valid)return new(true,[],false,strat,false,false,0,null,null,null,null,
            $"no candidate satisfies every rule and requested limit (rule: {rv.Detail}; CP-SAT: {c.Status}); a CP-SAT infeasibility claim is not an independent proof");
        artifact("plan.json",JsonSerializer.Serialize(new{choice=sch.Choice,start=sch.Start,makespan=v.Makespan,weightedTardiness=v.WeightedTardiness,cost=v.Cost,engineClaim=c.Status},Json.Options));
        return new(true,[],false,strat,true,v.Valid,FjspVerifier.Objective(f,v),lb,f.WeightedTardiness?"release/work tardiness bound":"job and workload bound",
            $"{f.Jobs} jobs, {f.Ops.Sum(o=>o.Length)} operations, {f.Machines} machines",null,v.Detail){Candidate=Cand(sch)};
    }
    public FamilyRun RunFallback(JsonElement data,EnginePolicy pol,Action<string,string> artifact,ref Timer t)
    {
        var err=new List<string>();var f=Load(data,err);t.Validate=t.Lap();if(f is null)return FamilyRun.Rejected(err);
        var r=FjspSolvers.Dispatch(f);t.Solve=t.Lap();var v=FjspVerifier.Check(f,r.Schedule!);t.Verify=t.Lap();
        return new(true,[],false,"dispatch rule (ECT)",true,v.Valid,FjspVerifier.Objective(f,v),FjspVerifier.LowerBound(f),"job and workload bound",$"{f.Jobs} jobs",null,v.Detail){Candidate=Cand(r.Schedule!)};
    }
    public bool CheckBound(JsonElement data,string method,long value,JsonElement? cert)
    {var f=Load(data,[]);return f is not null&&method is "release/work tardiness bound" or "job and workload bound"&&value<=FjspVerifier.LowerBound(f);}
    public PlanCheck CheckPlan(JsonElement data,JsonElement plan)=>PlanJson.Guard(()=>
    {
        var err=new List<string>();var f=Load(data,err);if(f is null)return new(false,0,"data rejected");
        var v=FjspVerifier.Check(f,new FjspSchedule(PlanJson.Get<int[][]>(plan,"choice"),PlanJson.Get<long[][]>(plan,"start")));
        return new(v.Valid,FjspVerifier.Objective(f,v),v.Detail);
    });
}
