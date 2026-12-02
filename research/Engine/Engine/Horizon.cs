using System.Diagnostics;
using ScaleBench;
using WowDi.Research.Certificates;
using WowDi.Research.Decomposition;
using WowDi.Research.Sparse;

namespace WowDi.Research.Engine;

/// <summary>Phase-7 study of short- vs long-horizon performance and plan stability (synthetic plant, shadow mode).
/// Rolling horizon / MPC: each week a policy plans a window from the CURRENT state with information available at that
/// time only (orders for the current week, noisy forecasts later, disruptions only once started), executes the first
/// week, and replans. Policies differ only in the window model (terminal value, capital cost, liquidity rows, change
/// penalties, freeze). Every executed week is verified exactly on the model it was planned with.
///
/// Evaluation at L = 1, 4, 13, 26, 52 weeks under equivalent terminal conditions: besides cash profit, each policy's
/// terminal state (raw and finished stock, purchases in transit, cash, receivables) is valued by the SAME continuation:
/// the departmental rule policy run for <see cref="Continuation"/> further weeks on the true world (identical demand and
/// disruptions), plus closing stock at cost. A policy therefore gains nothing from stock it cannot sell and loses nothing
/// for stock it built for sales just after L.</summary>
public static class Horizon
{
    public const int Continuation=8,MaxWindow=12;

    /// <summary>FreezeGuard: a frozen solve whose certified gap exceeds 20 % (or that finds nothing) is re-solved without the
    /// freeze (counted as a broken freeze): poor frozen incumbents must not be propagated week after week.</summary>
    /// <summary>FirmOrders (phase 8): purchase orders for next week are confirmed to suppliers when planned and can no longer be
    /// changed or cancelled — not by re-planning, not by a released (guarded) freeze, not by a fallback.</summary>
    public sealed record Policy(string Name,bool Engine,int Window=12,double TerminalAlpha=0,double CapitalRatePerWeek=0,bool Cash=false,long ChangeWeight=0,int Freeze=0,bool FreezeGuard=false,bool FirmOrders=false);

    public static readonly Policy[] Policies=
    [
        new("rule",false),
        new("engine-12",true),                                                  // phase-6 shadow policy
        new("engine-4",true,Window:4),                                          // short window: less speculative
        new("engine-12+tv",true,TerminalAlpha:0.8),                             // terminal inventory value
        new("engine-12+cc+cash",true,CapitalRatePerWeek:0.004,Cash:true),       // capital cost (~20 %/yr) + liquidity rows
        new("engine-12+stab",true,ChangeWeight:4),                              // change penalties (production + purchases)
        new("engine-12+freeze1",true,Freeze:1),                                 // the imminent week is frozen once planned
        new("engine-12+mpc",true,TerminalAlpha:0.8,CapitalRatePerWeek:0.004,Cash:true,ChangeWeight:4),
        // follow-up (after the first run): short window variants, guarded freeze
        new("engine-4+tv",true,Window:4,TerminalAlpha:0.8),
        new("engine-4+stab",true,Window:4,ChangeWeight:4),
        new("engine-4+cc+cash",true,Window:4,CapitalRatePerWeek:0.004,Cash:true),
        new("engine-4+mpc",true,Window:4,CapitalRatePerWeek:0.004,Cash:true,ChangeWeight:4),
        new("engine-12+freeze1g",true,Freeze:1,FreezeGuard:true),
        // phase 8: windows 2/4/8 with change penalties, penalty weights 16/64 (value of a new decision vs cost of change),
        // liquidity with a do-minimum fallback, firm purchase orders, guarded freeze with firm orders
        new("engine-2+stab",true,Window:2,ChangeWeight:4),
        new("engine-8+stab",true,Window:8,ChangeWeight:4),
        new("engine-4+stab16",true,Window:4,ChangeWeight:16),
        new("engine-4+stab64",true,Window:4,ChangeWeight:64),
        new("engine-4+stab+cash+firm",true,Window:4,ChangeWeight:4,CapitalRatePerWeek:0.004,Cash:true,FirmOrders:true),
        new("engine-12+freeze1g+firm",true,Freeze:1,FreezeGuard:true,FirmOrders:true),
    ];
    public static readonly string[] PhaseEight=["rule","engine-4+stab","engine-2+stab","engine-8+stab","engine-4+stab16","engine-4+stab64","engine-4+stab+cash+firm","engine-12+freeze1g+firm"];

    public sealed record State(long[] Raw,long[] InTransit,long[] Fg,long Cash,long Receivable);
    public sealed record WeekRow(int W,double DecisionMs,string Source,bool Verified,long Revenue,long CashCost,long Goodwill,long Served,long Demand,
        long Cash,double? GapPercent,double Nervousness,double PurchaseChange,int SetupChanges,bool FreezeBroken,bool CashBinding);
    public sealed record Eval(int L,long Profit,long ProfitAtCost,long ProfitWithContinuation,double ServiceLevel,long MinCash,int WeeksBelowReserve,
        double MeanNervousness,double MeanPurchaseChange,double SetupChangesPerWeek,long GoodwillCost,long EndFg,long EndRaw);
    public sealed record Run(string Policy,int Seed,int Products,double SecondsPerWeek,List<Eval> Evals,int Fallbacks,int Unverified,int FreezeBroken,
        double DecisionMsMean,double DecisionMsMax,List<WeekRow> Trace,int Escalations=0,long[][]? ExecutedPurchases=null,long[][]? PlannedNextPurchases=null);

    public const long OpeningCash=40_000,Reserve=10_000;

    public static List<Run> Study(int products,int weeks,int seed,double secs,IEnumerable<Policy>? policies=null,int[]? horizons=null)
    {
        horizons??=[1,4,13,26,52];horizons=horizons.Where(l=>l<=weeks).ToArray();
        var world=PlantV2.Generate(products,weeks+MaxWindow+Continuation,seed,"base",false);
        var ev=Shadow.Events(world,weeks+Continuation,seed);
        var rf=new Random(seed*31+7);int span=weeks+MaxWindow+Continuation;
        var noise=new double[span,world.P,world.C];for(int t=0;t<span;t++)for(int p=0;p<world.P;p++)for(int c=0;c<world.C;c++)noise[t,p,c]=0.8+0.4*rf.NextDouble();
        return (policies??Policies).Select(pol=>Simulate(world,ev,noise,weeks,seed,secs,pol,horizons)).ToList();
    }

    static long FgValue(PlantV2 w,int p,int t){long c=w.UnitCost[p];for(int m=0;m<w.Mat;m++)c+=w.Bom[p,m]*RawValue(w,m,t);return c;}
    static long RawValue(PlantV2 w,int m,int t)=>Enumerable.Range(0,w.V).Min(v=>w.PriceT[v,m,Math.Min(t,w.T-1)]);

    static Run Simulate(PlantV2 world,List<Shadow.Event> events,double[,,] noise,int weeks,int seed,double secs,Policy pol,int[] horizons)
    {
        int P=world.P,M=world.Mat,V=world.V,C=world.C;
        var st=new State((long[])world.InitRaw.Clone(),new long[M],new long[P],OpeningCash,0);
        var trace=new List<WeekRow>();var evals=new List<Eval>();
        long[]? prev=null;PlantV2? prevG=null;int fallbacks=0,unverified=0,freezeBroken=0;var executed=new List<long[]>();var plannedNext=new List<long[]>();
        for(int w=0;w<weeks;w++)
        {
            var sw=Stopwatch.StartNew();
            var (plan,g,src,gap,broken,cashBinding)=Decide(world,events,noise,w,st,pol,secs,prev,prevG);
            if(src.Contains("fallback",StringComparison.Ordinal))fallbacks++;
            if(broken)freezeBroken++;
            var m=g.BuildModel();var verified=SparseVerifier.Check(m,g.WithDeviations(plan),1).ExactFeasible;if(!verified)unverified++;
            var ms=sw.Elapsed.TotalMilliseconds;
            // stability vs last week's plan for the same absolute weeks (k = 0..3 of this window = k+1 of the previous one)
            double nerv=0,purch=0;int setupChanges=0;
            if(prev is not null&&prevG is not null)
            {
                long a=0,d=0,pa=0,pd=0;
                for(int k=0;k<4&&k+1<prevG.T&&k<g.T;k++)
                {
                    for(int p=0;p<P;p++){a+=prev[prevG.X(p,k+1)];d+=Math.Abs(prev[prevG.X(p,k+1)]-plan[g.X(p,k)]);if(k<2&&prev[prevG.Y(p,k+1)]!=plan[g.Y(p,k)])setupChanges++;}
                    for(int v=0;v<V;v++)for(int mm=0;mm<M;mm++){pa+=prev[prevG.B(v,mm,k+1)];pd+=Math.Abs(prev[prevG.B(v,mm,k+1)]-plan[g.B(v,mm,k)]);}
                }
                nerv=a==0?0:(double)d/a;purch=pa==0?0:(double)pd/pa;
            }
            executed.Add(Enumerable.Range(0,V*M).Select(i=>plan[g.B(i/M,i%M,0)]).ToArray());
            plannedNext.Add(g.T>1?Enumerable.Range(0,V*M).Select(i=>plan[g.B(i/M,i%M,1)]).ToArray():new long[V*M]);
            var (next,row)=Execute(world,g,plan,st,w);
            trace.Add(row with{DecisionMs=ms,Source=src,Verified=verified,GapPercent=gap,Nervousness=nerv,PurchaseChange=purch,SetupChanges=setupChanges,FreezeBroken=broken,CashBinding=cashBinding});
            st=next;prev=plan;prevG=g;
            if(horizons.Contains(w+1))evals.Add(Evaluate(world,events,noise,trace,st,w+1));
        }
        var dm=trace.Select(t=>t.DecisionMs).ToArray();
        return new(pol.Name,seed,P,secs,evals,fallbacks,unverified,freezeBroken,dm.Average(),dm.Max(),trace,trace.Count(t=>t.Source.StartsWith("escalation",StringComparison.Ordinal)),
            executed.ToArray(),plannedNext.ToArray());
    }

    static (long[] Plan,PlantV2 G,string Source,double? Gap,bool FreezeBroken,bool CashBinding) Decide(PlantV2 world,List<Shadow.Event> events,double[,,] noise,int w,State st,Policy pol,double secs,long[]? prev,PlantV2? prevG)
    {
        int P=world.P,M=world.Mat,V=world.V;
        PlantV2 Build(bool freeze)
        {
            var g=Shadow.Window(world,events,noise,w,st.Raw,st.InTransit,st.Fg,pol.Engine?pol.Window:MaxWindow);
            if(!pol.Engine)return g;
            if(pol.TerminalAlpha>0)
            {
                g.TerminalFg=Enumerable.Range(0,P).Select(p=>(long)(pol.TerminalAlpha*FgValue(world,p,w))).ToArray();
                g.TerminalRaw=Enumerable.Range(0,M).Select(m=>(long)(pol.TerminalAlpha*RawValue(world,m,w))).ToArray();
            }
            if(pol.CapitalRatePerWeek>0)
            {
                g.CashHoldFg=world.HoldFg;g.CashHoldRaw=world.HoldRaw;
                g.HoldFg=Enumerable.Range(0,P).Select(p=>world.HoldFg[p]+(long)Math.Ceiling(pol.CapitalRatePerWeek*FgValue(world,p,w))).ToArray();
                g.HoldRaw=Enumerable.Range(0,M).Select(m=>world.HoldRaw[m]+(long)Math.Ceiling(pol.CapitalRatePerWeek*RawValue(world,m,w))).ToArray();
            }
            if(pol.Cash)g.CashHeadroom=st.Cash-Reserve;
            if(pol.FirmOrders&&prev is not null&&prevG is not null)
            {g.Fixed??=new();for(int v=0;v<V;v++)for(int m=0;m<M;m++)g.Fixed[g.B(v,m,0)]=prev[prevG.B(v,m,1)];}   // irrevocable, whatever else changes
            if(prev is not null&&prevG is not null&&(pol.ChangeWeight>0||freeze))
            {
                g.Fixed??=new();
                if(pol.ChangeWeight>0)g.ChangePenalties=[];
                for(int k=0;k+1<prevG.T&&k<g.T;k++)
                {
                    for(int p=0;p<P;p++)
                    {
                        long tx=prev[prevG.X(p,k+1)];
                        if(freeze&&k<pol.Freeze){g.Fixed[g.X(p,k)]=tx;g.Fixed[g.Y(p,k)]=prev[prevG.Y(p,k+1)];}
                        else if(pol.ChangeWeight>0)g.ChangePenalties!.Add((g.X(p,k),tx,Math.Max(1,pol.ChangeWeight*(g.T-k)/g.T)));   // nearer weeks weigh more
                    }
                    if(pol.ChangeWeight>0)for(int v=0;v<V;v++)for(int m=0;m<M;m++)
                        g.ChangePenalties!.Add((g.B(v,m,k),prev[prevG.B(v,m,k+1)],Math.Max(1,pol.ChangeWeight/2*(g.T-k)/g.T)));   // purchase-order changes
                }
            }
            return g;
        }
        if(!pol.Engine){var gr=Build(false);return (gr.Baseline("siloed"),gr,"rule",null,false,false);}
        bool tryFreeze=pol.Freeze>0&&prev is not null;
        var g=Build(tryFreeze);var r=Solve(g,secs);bool broken=false;
        if(tryFreeze&&(r.Plan is null||pol.FreezeGuard&&!(r.Gap is {} gp&&gp<=20))){g=Build(false);r=Solve(g,secs);broken=true;}   // infeasible or poor under the freeze: re-open
        var m0=g.BuildModel();
        var rule=g.WithDeviations(g.Baseline("siloed"));var cr=SparseVerifier.Check(m0,rule,1);
        long[] plan;string src;
        if(r.Plan is {} p0&&SparseVerifier.Check(m0,g.WithDeviations(p0),1) is {ExactFeasible:true} cm&&(!cr.ExactFeasible||cm.Objective<=cr.Objective)){plan=p0;src="engine";}
        else if(cr.ExactFeasible){plan=g.Baseline("siloed");src=r.Plan is null?"engine:rule-fallback":"engine:rule-candidate-better";}
        else if(Liquidity.DoMinimum(g) is var dm&&SparseVerifier.Check(m0,dm,1).ExactFeasible){plan=dm[..g.Columns];src="fallback:do-minimum";}   // respects every limit, incl. cash
        else
        {   // NOTHING respects the limits (e.g. the till is empty even without new spending): a management escalation. The
            // simulation executes the least harmful plan (do-minimum without the cash rows) and records the week as insolvent.
            // least-shortfall plan (keeps selling and producing what pays; firm orders kept), executed as the escalated decision
            var ms=Build(false);ms.CashSlackPenalty=1000;var r3=Solve(ms,secs);
            if(r3.Plan is {} p3)return (p3,ms,"escalation:least-shortfall",null,broken,true);
            var plain=Build(false);plain.CashHeadroom=null;var dm2=Liquidity.DoMinimum(plain);
            return (dm2[..plain.Columns],plain,"escalation:insolvent",null,broken,true);
        }
        bool binding=false;
        if(g.CashHeadroom is {} hr)
        {   // is the liquidity row of period 0 active (within 5 %)?
            long out0=0;for(int p=0;p<P;p++){out0+=(g.UnitCost[p]+g.Kwh[p]*g.EPrice[0])*plan[g.X(p,0)]+g.SetupCost[p]*plan[g.Y(p,0)];for(int c=0;c<g.C;c++)out0+=g.Transport[c]*plan[g.Z(p,c,0)];}
            for(int v=0;v<V;v++)for(int m=0;m<M;m++)out0+=g.PriceT[v,m,0]*plan[g.B(v,m,0)];out0+=g.OtCost*plan[g.O(0)]+g.MaintCost*plan[g.W(0)];
            binding=out0>=hr*95/100;
        }
        return (plan,g,src,r.Gap,broken,binding);
    }

    static (long[]? Plan,double? Gap) Solve(PlantV2 g,double secs)
    {
        var budget=Stopwatch.StartNew();
        while(budget.Elapsed.TotalSeconds<0.3*secs){var lp=HighsBridge.Solve(g.BuildModel(),true,secs,1);if(lp.X is not {} x)break;var cuts=PlantCuts.Separate(g,x);if(cuts.Count==0)break;g.Cuts.AddRange(cuts);}
        var mc=g.BuildModel();var left=Math.Max(0.5,secs-budget.Elapsed.TotalSeconds);
        // MIP start: the rule plan when it is feasible for this window model (the search never starts below the rule)
        var rule=g.WithDeviations(g.Baseline("siloed"));
        var start=SparseVerifier.Check(mc,rule,1).ExactFeasible?rule:null;
        var mip=HighsBridge.Solve(mc,false,left,1,interruptAt:left,start:start);
        if(mip.X is not {} mx)return (null,null);
        var full=mx.Select(v=>(long)Math.Round(v)).ToArray();var plan=full[..g.Columns];
        double? gap=null;
        if(SparseVerifier.Check(mc,g.WithDeviations(plan),1) is {ExactFeasible:true} ok&&PlantCuts.Violations(g,plan)==0)
        {
            var lp2=HighsBridge.Solve(mc,true,secs,1);
            if(lp2.RowDual is {} y&&SafeBound.Cleaned(mc,y).Bound is {} b)gap=100*(ok.Objective-b).ToDouble()/Math.Max(1,Math.Abs(ok.Objective.ToDouble()));
        }
        return (plan,gap);
    }

    /// <summary>Executes period 0 of the plan on the true world: actual demand of this week, stocks, cash (revenue is
    /// received <see cref="PlantV2.ReceivableDelay"/> = 1 week after delivery).</summary>
    static (State,WeekRow) Execute(PlantV2 world,PlantV2 g,long[] plan,State s,int w)
    {
        int P=world.P,M=world.Mat,V=world.V,C=world.C;
        var raw=(long[])s.Raw.Clone();var fg=(long[])s.Fg.Clone();var inTransit=(long[])s.InTransit.Clone();
        long rev=0,cash=0,good=0,served=0,demand=0;
        for(int p=0;p<P;p++)
        {
            var x=plan[g.X(p,0)];fg[p]+=x;for(int mm=0;mm<M;mm++)raw[mm]-=world.Bom[p,mm]*x;
            cash+=world.UnitCost[p]*x+world.SetupCost[p]*plan[g.Y(p,0)]+world.Kwh[p]*g.EPrice[0]*x;
            for(int c=0;c<C;c++){var z=plan[g.Z(p,c,0)];fg[p]-=z;served+=z;demand+=g.Dem[p,c,0];rev+=world.Revenue[p]*z;cash+=world.Transport[c]*z;good+=world.Goodwill[p]*(g.Dem[p,c,0]-z);}
            cash+=world.HoldFg[p]*fg[p];
        }
        for(int mm=0;mm<M;mm++){raw[mm]+=inTransit[mm];inTransit[mm]=0;for(int v=0;v<V;v++){var b=plan[g.B(v,mm,0)];inTransit[mm]+=b;cash+=g.PriceT[v,mm,0]*b;}cash+=world.HoldRaw[mm]*raw[mm];}
        cash+=world.OtCost*plan[g.O(0)]+world.MaintCost*plan[g.W(0)];
        if(raw.Any(v=>v<0)||fg.Any(v=>v<0))throw new InvalidOperationException($"week {w}: executed plan drove stock negative (verification gap)");
        var newCash=s.Cash+s.Receivable-cash;   // last week's sales are paid now; this week's arrive next week
        return (new State(raw,inTransit,fg,newCash,rev),new WeekRow(w,0,"",true,rev,cash,good,served,demand,newCash,null,0,0,0,false,false));
    }

    static Eval Evaluate(PlantV2 world,List<Shadow.Event> events,double[,,] noise,List<WeekRow> trace,State st,int L)
    {
        long profit=trace.Sum(t=>t.Revenue-t.CashCost-t.Goodwill);   // goodwill = contractual penalty / lost-sales cost
        long AtCost(State s,int t){long v=0;for(int m=0;m<world.Mat;m++)v+=(s.Raw[m]+s.InTransit[m])*RawValue(world,m,t);for(int p=0;p<world.P;p++)v+=s.Fg[p]*FgValue(world,p,t);return v;}
        // equal terminal conditions: the same continuation (rule policy, true world) from each policy's terminal state
        var c=st;long cont=0;
        for(int k=0;k<Continuation;k++)
        {
            var g=Shadow.Window(world,events,noise,L+k,c.Raw,c.InTransit,c.Fg);var plan=g.Baseline("siloed");
            var (n,row)=Execute(world,g,plan,c,L+k);cont+=row.Revenue-row.CashCost-row.Goodwill;c=n;
        }
        var head=trace.Take(L).ToList();
        // revenue is recognised at delivery (receivables are cash timing only, never added again)
        return new(L,profit,profit+AtCost(st,L),profit+cont+AtCost(c,L+Continuation),
            (double)head.Sum(t=>t.Served)/Math.Max(1,head.Sum(t=>t.Demand)),head.Min(t=>t.Cash),head.Count(t=>t.Cash<Reserve),
            head.Skip(1).Select(t=>t.Nervousness).DefaultIfEmpty(0).Average(),head.Skip(1).Select(t=>t.PurchaseChange).DefaultIfEmpty(0).Average(),
            head.Skip(1).Select(t=>(double)t.SetupChanges).DefaultIfEmpty(0).Average(),head.Sum(t=>t.Goodwill),st.Fg.Sum(),st.Raw.Sum());
    }
}
