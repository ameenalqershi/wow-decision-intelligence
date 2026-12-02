using System.Text.Json;
using ScaleBench;
using WowDi.Research.Sparse;

namespace WowDi.Research.Engine;

/// <summary>Production under demand uncertainty (phase 8). First stage: integer production per product, shared capacity
/// (hours) and budget. Second stage (after demand is known): sales = min(production, demand), leftovers salvaged,
/// shortages penalised. The input states the uncertainty: a nominal forecast, and/or scenarios WITH probabilities,
/// and/or intervals. Methods: deterministic (nominal), expected value over the given scenarios (SAA), mean-CVaR with the
/// management's alpha/lambda, chance constraint on per-product service level (given probabilities), robust worst case over
/// the given intervals. Nothing is invented: a method whose inputs are missing is out of scope, not approximated.
/// All money values integer; probabilities as integer weights that must sum to the stated total.</summary>
public sealed record UpProduct(string Id,long Hours,long Cost,long Price,long Salvage,long ShortagePenalty,long Nominal,long? Low=null,long? High=null);
public sealed record UpScenario(string Id,long Weight,IReadOnlyList<long> Demand);
public sealed record UncertainData(IReadOnlyList<UpProduct> Products,long CapacityHours,long Budget,IReadOnlyList<UpScenario>? Scenarios,long? WeightTotal,
    string Method,double? CvarAlpha=null,double? CvarLambda=null,double? ServiceLevel=null);

public static class UncertainPlanning
{
    public static readonly string[] Methods=["deterministic","expected","cvar","chance","robust"];

    /// <summary>Profit of one product for production q and demand d (exact integer).</summary>
    public static long Profit(UpProduct p,long q,long d){long s=Math.Min(q,d);return s*p.Price+(q-s)*p.Salvage-(d-s)*p.ShortagePenalty-q*p.Cost;}

    public sealed record Evaluation(bool Feasible,long Nominal,double Expected,double Cvar,long Worst,double[] ServiceProb,string Detail);

    /// <summary>Independent evaluation of a production vector: capacity and budget, nominal profit, expected profit and
    /// CVaR over the given scenarios (exact sort of the loss distribution), worst case over the intervals, per-product
    /// probability of no shortage.</summary>
    public static Evaluation Evaluate(UncertainData u,long[] q,double alpha=0.9)
    {
        var P=u.Products;
        if(q.Length!=P.Count||q.Any(v=>v<0))return new(false,0,0,0,0,[],"shape or negative production");
        long hours=0,cost=0;for(int i=0;i<P.Count;i++){hours+=q[i]*P[i].Hours;cost+=q[i]*P[i].Cost;}
        if(hours>u.CapacityHours)return new(false,0,0,0,0,[],$"hours {hours} > capacity {u.CapacityHours}");
        if(cost>u.Budget)return new(false,0,0,0,0,[],$"cost {cost} > budget {u.Budget}");
        long nominal=Enumerable.Range(0,P.Count).Sum(i=>Profit(P[i],q[i],P[i].Nominal));
        double exp=double.NaN,cvar=double.NaN;var service=new double[P.Count];
        if(u.Scenarios is {Count:>0} sc&&u.WeightTotal is {} wt)
        {
            var prof=sc.Select(s=>(W:(double)s.Weight/wt,V:(double)Enumerable.Range(0,P.Count).Sum(i=>Profit(P[i],q[i],s.Demand[i])))).ToList();
            exp=prof.Sum(x=>x.W*x.V);
            // CVaR_alpha of the loss (= -profit): mean of the worst (1-alpha) probability mass
            double tail=1-alpha,acc=0,sum=0;
            foreach(var x in prof.OrderBy(x=>x.V)){var take=Math.Min(x.W,tail-acc);if(take<=0)break;sum+=take*-x.V;acc+=take;}
            cvar=tail>0?sum/tail:double.NaN;
            for(int i=0;i<P.Count;i++)service[i]=sc.Where(s=>s.Demand[i]<=q[i]).Sum(s=>(double)s.Weight/wt);
        }
        long worst=0;bool box=P.All(p=>p.Low is not null&&p.High is not null);
        if(box)for(int i=0;i<P.Count;i++)worst+=Math.Min(Profit(P[i],q[i],P[i].Low!.Value),Profit(P[i],q[i],P[i].High!.Value));   // concave in d: endpoints
        return new(true,nominal,exp,cvar,box?worst:long.MinValue,service,"ok");
    }

    /// <summary>The model for the chosen method (minimise -objective). Columns: q[i]; per scenario s: sales[s,i] (≤q, ≤d);
    /// CVaR: eta and excess[s]; chance: indicator z[s,i]; robust: t[i] epigraph.</summary>
    public static (SparseModel M,int Columns) Model(UncertainData u)
    {
        var P=u.Products;int n=P.Count;var b=new SparseBuilder("uncertain",false);var sc=u.Scenarios??[];long W=u.WeightTotal??1;
        var cols=new List<int>();var vals=new List<Q>();
        void Row(Q? lo,Q? hi){b.AddRow(cols.ToArray(),vals.ToArray(),lo,hi);cols.Clear();vals.Clear();}
        long cap=0;for(int i=0;i<n;i++)cap=Math.Max(cap,P[i].Hours>0?u.CapacityHours/P[i].Hours:u.Budget/Math.Max(1,P[i].Cost));
        // profit(q,d) = sales*(price-salvage+penalty) + q*(salvage-cost) - d*penalty  (sales = min(q,d), maximised by the model)
        Q Lin(int i)=>Q.Of(P[i].Salvage-P[i].Cost);Q Sal(int i)=>Q.Of(P[i].Price-P[i].Salvage+P[i].ShortagePenalty);
        int[] q=new int[n];var cz=new List<(int I,int Z,long W)>();
        switch(u.Method)
        {
            case "deterministic":
            {
                for(int i=0;i<n;i++)q[i]=b.AddColumn(0,null,true,-Lin(i));
                for(int i=0;i<n;i++){var s=b.AddColumn(0,P[i].Nominal,false,-Sal(i));cols.Add(s);vals.Add(1);cols.Add(q[i]);vals.Add(-1);Row(null,0);}
                break;
            }
            case "expected" or "cvar" or "chance":
            {
                for(int i=0;i<n;i++)q[i]=b.AddColumn(0,null,true,u.Method=="cvar"?-Lin(i)*Q.Of(1):-Lin(i));
                double lam=u.CvarLambda??0,alpha=u.CvarAlpha??0.9;
                int eta=-1;var excess=new int[sc.Count];
                if(u.Method=="cvar"){eta=b.AddColumn(null,null,false,Q.Of((long)Math.Round(lam*1e6),1_000_000));}
                for(int s=0;s<sc.Count;s++)
                {
                    var ws=Q.Of(sc[s].Weight,W);
                    var sales=new int[n];
                    for(int i=0;i<n;i++){sales[i]=b.AddColumn(0,sc[s].Demand[i],false,-ws*Sal(i));cols.Add(sales[i]);vals.Add(1);cols.Add(q[i]);vals.Add(-1);Row(null,0);}
                    if(u.Method=="cvar")
                    {   // excess_s >= loss_s - eta, loss_s = -profit_s ; objective adds lambda/(1-alpha) * sum w_s excess_s
                        excess[s]=b.AddColumn(0,null,false,Q.Of((long)Math.Round(lam*1e6),1_000_000)*ws/Q.Of((long)Math.Round((1-alpha)*1e6),1_000_000));
                        cols.Add(excess[s]);vals.Add(1);cols.Add(eta);vals.Add(1);
                        for(int i=0;i<n;i++){cols.Add(sales[i]);vals.Add(Sal(i));cols.Add(q[i]);vals.Add(Lin(i));}
                        long constPart=Enumerable.Range(0,n).Sum(i=>sc[s].Demand[i]*P[i].ShortagePenalty);
                        Row(constPart,null);   // excess + eta + sum(sales*Sal + q*Lin) >= sum(d*pen)  <=>  excess >= loss_s - eta
                    }
                    if(u.Method=="chance")
                        for(int i=0;i<n;i++)
                        {   // z=1 => q >= d_s (no shortage in s);  q - d_s*z >= 0
                            var z=b.AddColumn(0,1,true,Q.Zero);cols.Add(q[i]);vals.Add(1);cols.Add(z);vals.Add(-sc[s].Demand[i]);Row(0,null);
                            cz.Add((i,z,sc[s].Weight));
                        }
                }
                if(u.Method=="chance")for(int i=0;i<n;i++)
                {   // sum_s w_s z_si >= level * W
                    foreach(var (ii,z,w) in cz)if(ii==i){cols.Add(z);vals.Add(w);}
                    Row(Q.Of((long)Math.Ceiling((u.ServiceLevel??0)*W)),null);
                }
                break;
            }
            case "robust":
            {
                for(int i=0;i<n;i++)q[i]=b.AddColumn(0,null,true,Q.Zero);
                for(int i=0;i<n;i++)
                {   // t_i <= profit_i(q, low) and t_i <= profit_i(q, high); profit at a fixed d is concave piecewise in q: split by sales
                    var t=b.AddColumn(null,null,false,-1);
                    foreach(var d in new[]{P[i].Low!.Value,P[i].High!.Value})
                    {
                        var s=b.AddColumn(0,d,false,Q.Zero);cols.Add(s);vals.Add(1);cols.Add(q[i]);vals.Add(-1);Row(null,0);
                        cols.Add(t);vals.Add(1);cols.Add(s);vals.Add(-Sal(i));cols.Add(q[i]);vals.Add(-Lin(i));Row(null,-d*P[i].ShortagePenalty);
                    }
                }
                break;
            }
            default:throw new ArgumentException(u.Method);
        }
        for(int i=0;i<n;i++){cols.Add(q[i]);vals.Add(P[i].Hours);}Row(null,u.CapacityHours);
        for(int i=0;i<n;i++){cols.Add(q[i]);vals.Add(P[i].Cost);}Row(null,u.Budget);
        _=cap;
        return (b.Build(),n);
    }

    /// <summary>Solves the method's model; the production vector is the first n columns.</summary>
    public static long[]? Solve(UncertainData u,double seconds)
    {
        var (m,n)=Model(u);var r=HighsBridge.Solve(m,false,seconds,1,interruptAt:seconds);
        return r.X is {} x?x.Take(n).Select(v=>(long)Math.Round(v)).ToArray():null;
    }

    /// <summary>Out-of-sample statistics with stated confidence (phase 9). From an independent sample of demand vectors the
    /// plan never saw: mean profit with a two-sided confidence interval (normal approximation, z for the level), per-product
    /// service probability with a Wilson score interval, and whether a target service level is met WITH that confidence
    /// (the interval's lower end, not the point estimate, must reach the target).</summary>
    public sealed record Confidence(double Level,int Samples,double MeanProfit,double MeanLow,double MeanHigh,double[] Service,double[] ServiceLow,
        double[] ServiceHigh,bool[]? TargetMet);
    public static Confidence OutOfSample(UncertainData u,long[] q,IReadOnlyList<long[]> sample,double level=0.95,double? target=null)
    {
        if(sample.Count<2)throw new ArgumentException("at least two samples are needed for an interval");
        if(level is <=0.5 or >=1)throw new ArgumentOutOfRangeException(nameof(level));
        var z=NormalQuantile(0.5+level/2);var P=u.Products;int n=sample.Count;
        var prof=sample.Select(d=>(double)Enumerable.Range(0,P.Count).Sum(i=>Profit(P[i],q[i],d[i]))).ToArray();
        var mean=prof.Average();var sd=Math.Sqrt(prof.Sum(v=>(v-mean)*(v-mean))/(n-1));var half=z*sd/Math.Sqrt(n);
        var sv=new double[P.Count];var lo=new double[P.Count];var hi=new double[P.Count];
        for(int i=0;i<P.Count;i++)
        {
            var k=sample.Count(d=>d[i]<=q[i]);var ph=(double)k/n;sv[i]=ph;
            var den=1+z*z/n;var c=(ph+z*z/(2*n))/den;var w=z*Math.Sqrt(ph*(1-ph)/n+z*z/(4.0*n*n))/den;
            lo[i]=Math.Max(0,c-w);hi[i]=Math.Min(1,c+w);
        }
        return new(level,n,mean,mean-half,mean+half,sv,lo,hi,target is {} t?lo.Select(l=>l>=t).ToArray():null);
    }
    /// <summary>Standard normal quantile (Acklam's rational approximation, |error| &lt; 1.2e-9).</summary>
    public static double NormalQuantile(double p)
    {
        if(p is <=0 or >=1)throw new ArgumentOutOfRangeException(nameof(p));
        double[] a=[-3.969683028665376e+01,2.209460984245205e+02,-2.759285104469687e+02,1.383577518672690e+02,-3.066479806614716e+01,2.506628277459239e+00];
        double[] b=[-5.447609879822406e+01,1.615858368580409e+02,-1.556989798598866e+02,6.680131188771972e+01,-1.328068155288572e+01];
        double[] c=[-7.784894002430293e-03,-3.223964580411365e-01,-2.400758277161838e+00,-2.549732539343734e+00,4.374664141464968e+00,2.938163982698783e+00];
        double[] d=[7.784695709041462e-03,3.224671290700398e-01,2.445134137142996e+00,3.754408661907416e+00];
        const double pl=0.02425;
        if(p<pl){var q=Math.Sqrt(-2*Math.Log(p));return (((((c[0]*q+c[1])*q+c[2])*q+c[3])*q+c[4])*q+c[5])/((((d[0]*q+d[1])*q+d[2])*q+d[3])*q+1);}
        if(p>1-pl){var q=Math.Sqrt(-2*Math.Log(1-p));return -(((((c[0]*q+c[1])*q+c[2])*q+c[3])*q+c[4])*q+c[5])/((((d[0]*q+d[1])*q+d[2])*q+d[3])*q+1);}
        var qq=p-0.5;var r=qq*qq;
        return (((((a[0]*r+a[1])*r+a[2])*r+a[3])*r+a[4])*r+a[5])*qq/(((((b[0]*r+b[1])*r+b[2])*r+b[3])*r+b[4])*r+1);
    }

    /// <summary>Synthetic world: products with costs; the TRUE demand distribution (lognormal-ish, product-correlated) is
    /// used to draw the scenarios given to the engine (training) and an independent test set the engine never sees.</summary>
    public static (UncertainData Train,List<long[]> Test) World(int seed,string method,int products=4,int trainScenarios=40,int testScenarios=2000,double serviceLevel=0.8)
    {
        var r=new Random(seed);
        var mean=Enumerable.Range(0,products).Select(_=>60+r.Next(140)).ToArray();var cv=Enumerable.Range(0,products).Select(_=>0.15+0.5*r.NextDouble()).ToArray();
        long[] Draw(Random rr){var common=Normal(rr);return Enumerable.Range(0,products).Select(i=>Math.Max(0L,(long)Math.Round(mean[i]*Math.Exp(cv[i]*(0.6*common+0.8*Normal(rr))-cv[i]*cv[i]/2)))).ToArray();}
        static double Normal(Random rr){var u1=1-rr.NextDouble();var u2=rr.NextDouble();return Math.Sqrt(-2*Math.Log(u1))*Math.Cos(2*Math.PI*u2);}
        var train=Enumerable.Range(0,trainScenarios).Select(_=>Draw(r)).ToList();var test=Enumerable.Range(0,testScenarios).Select(_=>Draw(new Random(r.Next()))).ToList();
        var prods=Enumerable.Range(0,products).Select(i=>
        {
            long cost=20+r.Next(30),price=cost+15+r.Next(60);
            var col=train.Select(d=>d[i]).OrderBy(v=>v).ToList();
            return new UpProduct($"P{i}",1+r.Next(3),cost,price,cost/4,r.Next(25),mean[i],col[(int)(0.05*col.Count)],col[(int)(0.95*col.Count)-1]);
        }).ToList();
        long hours=(long)(prods.Sum(p=>p.Hours*p.Nominal)*(0.8+0.4*r.NextDouble()));
        var data=new UncertainData(prods,hours,prods.Sum(p=>p.Cost*p.Nominal)*2,train.Select((d,k)=>new UpScenario($"s{k}",1,d)).ToList(),train.Count,method,
            method=="cvar"?0.9:null,method=="cvar"?0.5:null,method=="chance"?serviceLevel:null);
        return (data,test);
    }
}

/// <summary>Engine handler for planning under uncertainty.</summary>
public sealed class UncertainHandler:IRecoverableHandler
{
    public string Family=>"uncertain-production";
    static UncertainData? Load(JsonElement data,List<string> err)
    {
        UncertainData? u;try{u=data.Deserialize<UncertainData>(Json.Options);}catch(JsonException ex){err.Add(ex.Message);return null;}
        if(u is null||u.Products is not {Count:>=1 and <=200}){err.Add("1..200 products");return null;}
        if(!UncertainPlanning.Methods.Contains(u.Method))err.Add("method must be stated: deterministic | expected | cvar | chance | robust");
        if(u.Products.Any(p=>p.Hours<0||p.Cost<0||p.Price<0||p.Salvage<0||p.ShortagePenalty<0||p.Nominal<0||p.Salvage>p.Cost))err.Add("hours, costs, prices >= 0 and salvage <= cost");
        if(u.Products.Select(p=>p.Id).Distinct().Count()!=u.Products.Count)err.Add("duplicate product id");
        if(u.CapacityHours<0||u.Budget<0)err.Add("capacity and budget >= 0");
        bool needScen=u.Method is "expected" or "cvar" or "chance";
        if(needScen)
        {
            // probabilities are an INPUT: scenarios with integer weights summing to the stated total; never assumed uniform
            if(u.Scenarios is not {Count:>=1 and <=5000}||u.WeightTotal is not {} wt||wt<=0)err.Add($"method '{u.Method}' needs scenarios with weights and their total (no probabilities are assumed)");
            else
            {
                if(u.Scenarios.Any(s=>s.Weight<=0||s.Demand is null||s.Demand.Count!=u.Products.Count||s.Demand.Any(d=>d<0)))err.Add("every scenario: weight > 0 and one demand >= 0 per product");
                else if(u.Scenarios.Sum(s=>s.Weight)!=wt)err.Add($"scenario weights sum to {u.Scenarios.Sum(s=>s.Weight)}, stated total {wt} (inconsistent probabilities)");
                if(u.Scenarios.Select(s=>s.Id).Distinct().Count()!=u.Scenarios.Count)err.Add("duplicate scenario id");
            }
        }
        if(u.Method=="cvar"&&!(u.CvarAlpha is >0 and <1&&u.CvarLambda is >=0 and <=100))err.Add("cvar needs the management's alpha in (0,1) and lambda in [0,100]");
        if(u.Method=="chance"&&!(u.ServiceLevel is >0 and <=1))err.Add("chance needs the required service level in (0,1]");
        if(u.Method=="robust"&&u.Products.Any(p=>p.Low is null||p.High is null||p.Low<0||p.Low>p.High))err.Add("robust needs a demand interval [low, high] for every product (low <= high)");
        return err.Count>0?null:u;
    }
    static double Score(UncertainData u,UncertainPlanning.Evaluation e)=>u.Method switch
    {
        "deterministic"=>e.Nominal,"expected" or "chance"=>e.Expected,"cvar"=>e.Expected-(u.CvarLambda??0)*e.Cvar,"robust"=>e.Worst,_=>double.NaN,
    };
    public FamilyRun Run(JsonElement data,EnginePolicy pol,WowDi.Research.Families.Selector sel,Action<string,string> artifact,ref Timer t)
    {
        var err=new List<string>();var u=Load(data,err);t.Validate=t.Lap();if(u is null)return FamilyRun.Rejected(err);
        t.Select=t.Lap();var q=UncertainPlanning.Solve(u,pol.BudgetSeconds);t.Solve=t.Lap();
        if(q is null)return new(true,[],false,u.Method,false,false,0,null,null,null,null,"no plan within the budget");
        var e=UncertainPlanning.Evaluate(u,q,u.CvarAlpha??0.9);t.Verify=t.Lap();
        if(!e.Feasible)return new(true,[],false,u.Method,true,false,0,null,null,null,null,e.Detail);
        if(u.Method=="chance"&&e.ServiceProb.Any(p=>p+1e-12<(u.ServiceLevel??0)))return new(true,[],false,u.Method,true,false,0,null,null,null,null,"service level not met in the given scenarios");
        artifact("plan.json",JsonSerializer.Serialize(new{production=q,e.Nominal,e.Expected,cvar90=e.Cvar,worst=e.Worst==long.MinValue?(long?)null:e.Worst,serviceProbability=e.ServiceProb},Json.Options));
        // objective reported as -score (minimisation convention), rounded down; no bound is claimed for this family yet
        return new(true,[],false,u.Method,true,true,-(long)Math.Floor(Score(u,e)),null,null,$"{u.Products.Count} products, {u.Scenarios?.Count??0} scenarios",null,
            $"nominal {e.Nominal}, expected {e.Expected:0.##}, CVaR90 loss {e.Cvar:0.##}, worst {(e.Worst==long.MinValue?"n/a":e.Worst.ToString(System.Globalization.CultureInfo.InvariantCulture))} (uncertainty as given in the input only)")
            {Candidate=PlanJson.Of(new{production=q})};
    }
    public FamilyRun RunFallback(JsonElement data,EnginePolicy pol,Action<string,string> artifact,ref Timer t)
    {
        var err=new List<string>();var u=Load(data,err);t.Validate=t.Lap();if(u is null)return FamilyRun.Rejected(err);
        var q=new long[u.Products.Count];var e=UncertainPlanning.Evaluate(u,q,u.CvarAlpha??0.9);   // produce nothing: always feasible
        return new(true,[],false,"no production (fallback)",true,true,-(long)Math.Floor(Score(u,e)),null,null,"",null,"fallback"){Candidate=PlanJson.Of(new{production=q})};
    }
    public PlanCheck CheckPlan(JsonElement data,JsonElement plan)=>PlanJson.Guard(()=>
    {
        var u=Load(data,[]);if(u is null)return new(false,0,"data rejected");var q=PlanJson.Get<long[]>(plan,"production");
        var e=UncertainPlanning.Evaluate(u,q,u.CvarAlpha??0.9);if(!e.Feasible)return new(false,0,e.Detail);
        if(u.Method=="chance"&&e.ServiceProb.Any(p=>p+1e-12<(u.ServiceLevel??0)))return new(false,0,"service level not met");
        return new(true,-(long)Math.Floor(Score(u,e)),"ok");
    });
}
