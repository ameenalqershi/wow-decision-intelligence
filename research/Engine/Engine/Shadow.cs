using System.Diagnostics;
using ScaleBench;
using WowDi.Research.Certificates;
using WowDi.Research.Decomposition;
using WowDi.Research.Sparse;

namespace WowDi.Research.Engine;

/// <summary>Shadow-mode industrial simulation (isolated, synthetic). A "true" plant year is generated; each week a policy
/// plans a 12-week window from the CURRENT state (raw and finished stock, purchases in transit) using actual orders for
/// the current week and forecasts (noisy) for later weeks, and only disruptions that have already started. Only the
/// first week is executed (the past is never changed); random disruptions then occur and the next week replans.
/// The engine policy and the departmental rule policy face identical demand and disruptions (common random numbers).
/// Every executed week is verified exactly on that week's window model before execution.</summary>
public static class Shadow
{
    public sealed record Week(int W,double DecisionMs,string Source,bool Verified,long Revenue,long Cost,long Served,long Demand,long Kwh,long OvertimeShifts,int Events,double? GapPercent,double PlanChange);
    public sealed record Report(string Policy,int Weeks,int Seed,long Profit,long ClosingInventoryValue,long ProfitWithInventory,long Revenue,long Cost,double ServiceLevel,long Kwh,long EndFgStock,long EndRawStock,
        int Fallbacks,int Unverified,double DecisionMsMean,double DecisionMsMedian,double DecisionMsMax,double PlanStability,double? MeanGap,List<Week> Trace);

    const int H=12;

    public static (Report Engine,Report Rule) Run(int products,int weeks,int seed,double secondsPerWeek)
    {
        var world=PlantV2.Generate(products,weeks+H,seed,"base",false);   // true demand, prices, capacities
        var ev=Events(world,weeks,seed);
        return (Simulate(world,ev,weeks,seed,secondsPerWeek,engine:true),Simulate(world,ev,weeks,seed,secondsPerWeek,engine:false));
    }

    internal sealed record Event(int Start,int Length,string Kind,double Factor);

    internal static List<Event> Events(PlantV2 w,int weeks,int seed)
    {
        var r=new Random(seed*7919+1);var list=new List<Event>();
        for(int t=0;t<weeks;t++)
        {
            if(r.NextDouble()<0.06)list.Add(new(t,1+r.Next(2),"breakdown",0.4));
            if(r.NextDouble()<0.04)list.Add(new(t,2,"supplier",0));
            if(r.NextDouble()<0.03)list.Add(new(t,weeks,"price",1.3));
            if(r.NextDouble()<0.05)list.Add(new(t,2,"surge",1.5));
            if(r.NextDouble()<0.03)list.Add(new(t,1,"transport",0.5));
        }
        return list;
    }

    static Report Simulate(PlantV2 world,List<Event> events,int weeks,int seed,double secs,bool engine)
    {
        int P=world.P,M=world.Mat,V=world.V,C=world.C;
        var raw=(long[])world.InitRaw.Clone();var fg=new long[P];var inTransit=new long[M];
        var rf=new Random(seed*31+7);   // forecast noise: same sequence for both policies
        var noise=new double[weeks+H,P,C];for(int t=0;t<weeks+H;t++)for(int p=0;p<P;p++)for(int c=0;c<C;c++)noise[t,p,c]=0.8+0.4*rf.NextDouble();
        var trace=new List<Week>();long[]? prevNext=null;
        for(int w=0;w<weeks;w++)
        {
            var g=Window(world,events,noise,w,raw,inTransit,fg);
            var sw=Stopwatch.StartNew();long[]? plan=null;string src;double? gap=null;
            var m0=g.BuildModel();
            if(engine)
            {
                var budget=Stopwatch.StartNew();
                while(budget.Elapsed.TotalSeconds<0.3*secs){var lp=HighsBridge.Solve(g.BuildModel(),true,secs,1);if(lp.X is not {} x)break;var cuts=PlantCuts.Separate(g,x);if(cuts.Count==0)break;g.Cuts.AddRange(cuts);}
                var mc=g.BuildModel();var left=Math.Max(0.5,secs-budget.Elapsed.TotalSeconds);
                var mip=HighsBridge.Solve(mc,false,left,1,interruptAt:left);
                if(mip.X is {} mx){plan=mx.Select(v=>(long)Math.Round(v)).ToArray();src="engine";}else src="fallback";
                if(plan is not null&&SparseVerifier.Check(m0,plan,1) is {ExactFeasible:true} ok)
                {
                    var lp2=HighsBridge.Solve(mc,true,secs,1);
                    if(lp2.RowDual is {} y&&PlantCuts.Violations(g,plan)==0&&SafeBound.Cleaned(mc,y).Bound is {} b)gap=100*(ok.Objective-b).ToDouble()/Math.Max(1,Math.Abs(ok.Objective.ToDouble()));
                }
                else{plan=null;src="fallback";}
            }
            else src="rule";
            var rulePlan=g.Baseline("siloed");
            if(engine&&plan is not null)
            {   // candidate set {MIP plan, rule plan}: keep the better exactly verified window objective (never trust a weak incumbent)
                var cm=SparseVerifier.Check(m0,plan,1);var cr=SparseVerifier.Check(m0,rulePlan,1);
                if(cr.ExactFeasible&&(!cm.ExactFeasible||cr.Objective<cm.Objective)){plan=rulePlan;src="engine:rule-candidate-better";}
            }
            plan??=rulePlan;
            var verified=SparseVerifier.Check(m0,plan,1).ExactFeasible;
            var ms=sw.Elapsed.TotalMilliseconds;
            // plan stability: how much of next week's planned production changed since last week's plan
            double change=0;
            if(prevNext is not null){long a=0,d=0;for(int p=0;p<P;p++){a+=prevNext[p];d+=Math.Abs(prevNext[p]-plan[g.X(p,0)]);}change=a==0?0:(double)d/a;}
            prevNext=Enumerable.Range(0,P).Select(p=>plan[g.X(p,1)]).ToArray();
            // execute week w (period 0 of the window); actual demand = window demand for period 0 (orders), already exact
            long rev=0,cost=0,served=0,demand=0,kwh=0;
            for(int p=0;p<P;p++)
            {
                var x=plan[g.X(p,0)];fg[p]+=x;for(int mm=0;mm<M;mm++)raw[mm]-=g.Bom[p,mm]*x;
                cost+=g.UnitCost[p]*x+g.SetupCost[p]*plan[g.Y(p,0)]+g.Kwh[p]*g.EPrice[0]*x;kwh+=g.Kwh[p]*x;
                for(int c=0;c<C;c++){var z=plan[g.Z(p,c,0)];fg[p]-=z;served+=z;demand+=g.Dem[p,c,0];rev+=g.Revenue[p]*z;cost+=g.Transport[c]*z+g.Goodwill[p]*(g.Dem[p,c,0]-z);}
                cost+=g.HoldFg[p]*fg[p];
            }
            for(int mm=0;mm<M;mm++){raw[mm]+=inTransit[mm];inTransit[mm]=0;for(int v=0;v<V;v++){var b=plan[g.B(v,mm,0)];inTransit[mm]+=b;cost+=g.PriceT[v,mm,0]*b;}cost+=g.HoldRaw[mm]*raw[mm];}
            cost+=g.OtCost*plan[g.O(0)]+g.MaintCost*plan[g.W(0)];
            if(raw.Any(v=>v<0)||fg.Any(v=>v<0))throw new InvalidOperationException($"week {w}: executed plan drove stock negative (verification gap)");
            trace.Add(new(w,ms,src,verified,rev,cost,served,demand,kwh,plan[g.O(0)],events.Count(e=>e.Start==w),gap,change));
        }
        var dm=trace.Select(t=>t.DecisionMs).OrderBy(x=>x).ToArray();
        // closing stock valued at cost (cheapest current price for raw; unit cost + materials for finished goods), so
        // stock bought or made for later weeks is not counted as a pure loss at the end of the simulated horizon
        long matVal(int m)=>Enumerable.Range(0,V).Min(v=>world.PriceT[v,m,weeks]);
        long inv=0;for(int m=0;m<M;m++)inv+=(raw[m]+inTransit[m])*matVal(m);
        for(int p=0;p<P;p++){long c=world.UnitCost[p];for(int m=0;m<M;m++)c+=world.Bom[p,m]*matVal(m);inv+=fg[p]*c;}
        long profit=trace.Sum(t=>t.Revenue-t.Cost);
        return new(engine?"engine":"departmental rule",weeks,seed,profit,inv,profit+inv,trace.Sum(t=>t.Revenue),trace.Sum(t=>t.Cost),
            (double)trace.Sum(t=>t.Served)/Math.Max(1,trace.Sum(t=>t.Demand)),trace.Sum(t=>t.Kwh),fg.Sum(),raw.Sum(),
            trace.Count(t=>t.Source=="fallback"),trace.Count(t=>!t.Verified),dm.Average(),dm[dm.Length/2],dm[^1],
            1-trace.Skip(1).Average(t=>t.PlanChange),trace.Any(t=>t.GapPercent is not null)?trace.Where(t=>t.GapPercent is not null).Average(t=>t.GapPercent!.Value):null,trace);
    }

    /// <summary>12-week window starting at week w: actual orders for week w, noisy forecasts later; disruptions only if
    /// already started (not anticipated); current stocks and in-transit purchases as opening state.</summary>
    internal static PlantV2 Window(PlantV2 world,List<Event> events,double[,,] noise,int w,long[] raw,long[] inTransit,long[] fg,int H=H)
    {
        int P=world.P,M=world.Mat,V=world.V,C=world.C;
        var g=new PlantV2{P=P,T=H,Mat=M,V=V,C=C,Scenario=$"week{w}",Bom=world.Bom,UnitCost=world.UnitCost,SetupCost=world.SetupCost,HoldFg=world.HoldFg,
            Goodwill=world.Goodwill,Hours=world.Hours,SetupHours=world.SetupHours,Revenue=world.Revenue,Kwh=world.Kwh,HoldRaw=world.HoldRaw,Price=world.Price,
            Transport=world.Transport,OtHours=world.OtHours,OtCost=world.OtCost,OtMax=world.OtMax,XMax=world.XMax,
            MaintHours=world.MaintHours,MaintCost=world.MaintCost};
        g.InitRaw=new long[M];for(int m=0;m<M;m++)g.InitRaw[m]=raw[m]+inTransit[m];
        g.InitFg=(long[])fg.Clone();
        g.Dem=new long[P,C,H];g.SupCap=new long[V,M,H];g.PriceT=new long[V,M,H];
        g.RegHours=new long[H];g.TruckCap=new long[H];g.EPrice=new long[H];g.ECap=new long[H];
        // fixed preventive-maintenance calendar (every 4 weeks), identical for every policy: it cannot drift in a rolling plan
        g.MaintWindow=4;g.Fixed=new Dictionary<int,long>();for(int k=0;k<H;k++)g.Fixed[g.W(k)]=(w+k)%4==0?1:0;
        var active=events.Where(e=>e.Start<=w&&w<e.Start+e.Length).ToList();
        for(int k=0;k<H;k++)
        {
            int t=w+k;
            for(int p=0;p<P;p++)for(int c=0;c<C;c++)
            {
                double d=world.Dem[p,c,t];
                foreach(var e in events)if(e.Kind=="surge"&&e.Start<=t&&t<e.Start+e.Length&&(k==0||e.Start<=w))d*=e.Factor;   // future surges unknown
                g.Dem[p,c,k]=k==0?(long)d:(long)Math.Round(d*noise[t,p,c]);
            }
            g.RegHours[k]=world.RegHours[t];g.TruckCap[k]=world.TruckCap[t];g.EPrice[k]=world.EPrice[t];g.ECap[k]=world.ECap[t];
            for(int v=0;v<V;v++)for(int m=0;m<M;m++){g.SupCap[v,m,k]=world.SupCap[v,m,t];g.PriceT[v,m,k]=world.PriceT[v,m,t];}
            foreach(var e in active.Where(e=>t<e.Start+e.Length))
            {
                if(e.Kind=="breakdown")g.RegHours[k]=(long)(g.RegHours[k]*e.Factor);
                if(e.Kind=="transport")g.TruckCap[k]=(long)(g.TruckCap[k]*e.Factor);
                if(e.Kind=="supplier")for(int m=0;m<M;m++){int cheapest=Enumerable.Range(0,V).OrderBy(v=>world.Price[v,m]).First();g.SupCap[cheapest,m,k]=0;}
            }
            foreach(var e in active.Where(e=>e.Kind=="price"))for(int v=0;v<V;v++)for(int m=0;m<M;m++)g.PriceT[v,m,k]=(long)Math.Ceiling(g.PriceT[v,m,k]*e.Factor);
        }
        return g;
    }
}
