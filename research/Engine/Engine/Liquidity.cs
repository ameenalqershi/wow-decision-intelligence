using System.Text.Json;
using WowDi.Research.Decomposition;
using WowDi.Research.Sparse;

namespace WowDi.Research.Engine;

/// <summary>Phase 8 liquidity protection for the factory family.
/// <para>CashFlowVerifier: independent of the model's cash rows; recomputes every period's cash balance from the request
/// data (prices, payroll, terms, collections, credit) period by period, in exact rationals, and checks reserve and credit
/// limit in every period.</para>
/// <para>ObligationBound: a certificate that NO plan can keep the reserve: an upper bound on the cash balance of every
/// plan (all demand sold and collected as early as the terms allow, no variable cost, full credit line, mandatory
/// maintenance and scheduled obligations paid). If it is below the reserve in some period, infeasibility is proven.</para>
/// <para>DoMinimum: the liquidity fallback (produce and buy nothing, mandatory maintenance only) and the shortfall report
/// for management when even that breaks the reserve.</para></summary>
/// <summary>Management measures of a factory plan recomputed from the request data (independent of the model rows), and
/// the check of the hard limits in ObjectiveSpec.</summary>
public static class FactoryKpi
{
    public sealed record Kpi(long MaxInventory,long Energy,long LostSales,long OvertimeShifts);
    public static Kpi Of(FactoryData f,PlantV2 g,long[] x)
    {
        long inv=0;for(int t=0;t<f.Periods;t++){long s=0;for(int p=0;p<f.Products.Count;p++)s+=x[g.F(p,t)];inv=Math.Max(inv,s);}
        long kwh=0;for(int p=0;p<f.Products.Count;p++)for(int t=0;t<f.Periods;t++)kwh+=f.Products[p].Kwh*x[g.X(p,t)];
        long lost=0;for(int p=0;p<f.Products.Count;p++)for(int c=0;c<f.Customers.Count;c++)for(int t=0;t<f.Periods;t++)lost+=x[g.U(p,c,t)];
        long ot=0;for(int t=0;t<f.Periods;t++)ot+=x[g.O(t)];
        return new(inv,kwh,lost,ot);
    }
    /// <summary>Sector rules recomputed from the data: FIFO shelf life (no unit older than its shelf life in stock) and
    /// whole batches.</summary>
    public static string? SectorViolation(FactoryData f,PlantV2 g,long[] x)
    {
        for(int p=0;p<f.Products.Count;p++)
        {
            var pr=f.Products[p];
            if(pr.BatchSize is >1 and var bs)for(int t=0;t<f.Periods;t++)if(x[g.X(p,t)]%bs!=0)return $"{pr.Id} period {t}: {x[g.X(p,t)]} is not a whole number of batches of {bs}";
            if(pr.ShelfLife is {} L)
            {   // FIFO: sales take the oldest units first; any unit older than L at the end of a period is a violation
                var lots=new Queue<(int Made,long Qty)>();
                for(int t=0;t<f.Periods;t++)
                {
                    if(x[g.X(p,t)]>0)lots.Enqueue((t,x[g.X(p,t)]));
                    long sold=0;for(int c=0;c<f.Customers.Count;c++)sold+=x[g.Z(p,c,t)];
                    while(sold>0&&lots.Count>0){var (m,q)=lots.Dequeue();var take=Math.Min(q,sold);sold-=take;if(q>take){var rest=new Queue<(int,long)>();rest.Enqueue((m,q-take));foreach(var l in lots)rest.Enqueue(l);lots=rest;}}
                    if(lots.Any(l=>t-l.Made+1>L&&l.Qty>0))return $"{pr.Id} period {t}: stock older than its shelf life of {L}";
                }
            }
        }
        return null;
    }

    public static string? Violation(FactoryData f,Kpi k)
    {
        if(f.Objectives?.Limits is not {} l)return null;
        foreach(var (name,v,lim) in new[]{("inventory",k.MaxInventory,l.GetValueOrDefault("inventory",long.MaxValue)),("energy",k.Energy,l.GetValueOrDefault("energy",long.MaxValue)),
            ("lostSales",k.LostSales,l.GetValueOrDefault("lostSales",long.MaxValue)),("overtime",k.OvertimeShifts,l.GetValueOrDefault("overtime",long.MaxValue))})
            if(v>lim)return $"{name} {v} above the management limit {lim}";
        return null;
    }
}

public static class Liquidity
{
    public sealed record CashTrace(bool Ok,IReadOnlyList<Q> Balance,IReadOnlyList<long> Borrowed,string Detail,long PayablesAfterHorizon);

    static Dictionary<string,int> Sid(FactoryData f)=>f.Offers.Select(o=>o.Supplier).Distinct(StringComparer.Ordinal).Select((s,i)=>(s,i)).ToDictionary(x=>x.s,x=>x.i,StringComparer.Ordinal);

    /// <summary>Exact per-period cash check of a full plan vector (base columns + credit columns) laid out as in g.</summary>
    public static CashTrace Check(FactoryData f,PlantV2 g,long[] x)
    {
        var fi=f.Finance!;int T=f.Periods;
        if(x.Length!=g.TotalColumns)return new(false,[],[],$"plan has {x.Length} columns, expected {g.TotalColumns}",0);
        var sid=Sid(f);var pid=f.Products.Select((p,i)=>(p.Id,i)).ToDictionary(z=>z.Id,z=>z.i);var mid=f.Materials.Select((m,i)=>(m.Id,i)).ToDictionary(z=>z.Id,z=>z.i);
        var bal=new List<Q>();var borrowed=new List<long>();Q cash=fi.OpeningCash;long prevL=0;
        for(int t=0;t<T;t++)
        {
            long lt=g.HasCredit?x[g.L(t)]:0;
            if(lt<0||lt>fi.CreditLimit)return new(false,bal,borrowed,$"period {t}: borrowing {lt} outside 0..{fi.CreditLimit}",0);
            Q inflow=fi.ScheduledCollections[t]+(lt-prevL);
            Q outflow=fi.Payroll[t]+fi.FixedExpenses[t]+fi.Commitments[t]+fi.ExistingPayables[t];
            if(t>0&&fi.CreditRateBp>0)outflow+=Q.Of(prevL*fi.CreditRateBp,10000);
            foreach(var p in f.Products)
            {
                int i=pid[p.Id];
                outflow+=(p.UnitCost+p.Kwh*f.EnergyPrice[t])*x[g.X(i,t)]+p.SetupCost*x[g.Y(i,t)]+p.Holding*x[g.F(i,t)];
                for(int c=0;c<f.Customers.Count;c++)
                {
                    outflow+=f.Customers[c].TransportCost*x[g.Z(i,c,t)];
                    int sold=t-fi.CustomerCollectionDelay;if(sold>=0)inflow+=p.Revenue*x[g.Z(i,c,sold)];
                }
            }
            foreach(var m in f.Materials)outflow+=m.Holding*x[g.Rw(mid[m.Id],t)];
            foreach(var o in f.Offers){int ordered=t-fi.SupplierPaymentDelay;if(ordered>=0)outflow+=o.Price[ordered]*x[g.B(sid[o.Supplier],mid[o.Material],ordered)];}
            outflow+=f.Overtime.CostPerShift*x[g.O(t)]+f.Maintenance.Cost*x[g.W(t)];
            if(fi.Timing=="outflows-first")
            {   // payments leave first (borrowing is available at the start of the period), collections arrive afterwards
                var low=cash+(lt-prevL)-outflow;
                if(low<fi.Reserve)return new(false,bal,borrowed,$"period {t}: cash {low} below the reserve {fi.Reserve} after the period's payments, before its collections",0);
            }
            cash+=inflow-outflow;bal.Add(cash);borrowed.Add(lt);prevL=lt;
            if(cash<fi.Reserve)return new(false,bal,borrowed,$"period {t}: cash {cash} below the reserve {fi.Reserve}",0);
        }
        long after=0;
        for(int t=Math.Max(0,T-fi.SupplierPaymentDelay);t<T;t++)foreach(var o in f.Offers)after+=o.Price[t]*x[g.B(sid[o.Supplier],mid[o.Material],t)];
        return new(true,bal,borrowed,"cash at or above the reserve in every period",after);
    }

    public sealed record Certificate(int Period,long UpperBound,long Reserve,string Explanation);

    /// <summary>Proof that no plan keeps the reserve (null when the bound does not exclude every plan). Re-checkable from
    /// the request data alone.</summary>
    public static Certificate? ObligationBound(FactoryData f)
    {
        var fi=f.Finance!;int T=f.Periods;var rev=f.Products.ToDictionary(p=>p.Id,p=>p.Revenue,StringComparer.Ordinal);
        var maxRevenue=new long[T];foreach(var d in f.Demand)maxRevenue[d.Period]+=d.Quantity*rev[d.Product];
        long ub=fi.OpeningCash+fi.CreditLimit;long collectible=0;bool late=fi.Timing=="outflows-first";
        for(int t=0;t<T;t++)
        {
            // outflows-first: the binding moment is after period t's payments and BEFORE its collections
            ub+=(late?(t>0?fi.ScheduledCollections[t-1]:0):fi.ScheduledCollections[t])-fi.Payroll[t]-fi.FixedExpenses[t]-fi.Commitments[t]-fi.ExistingPayables[t];
            int sold=t-fi.CustomerCollectionDelay-(late?1:0);if(sold>=0)collectible+=maxRevenue[sold];
            int W=f.Maintenance.Window;long maint=0;for(int s=0;s+W<=T;s+=W)if(s+W-1<=t)maint+=f.Maintenance.Cost;   // one maintenance per complete window, paid by its end
            var bound=ub+collectible-maint;
            if(bound<fi.Reserve)
                return new(t,bound,fi.Reserve,$"period {t}: even with all demand sold and collected as early as the terms allow, no production or purchase cost, " +
                    $"the full credit line ({fi.CreditLimit}) and only mandatory obligations, cash can be at most {bound} < reserve {fi.Reserve}");
        }
        return null;
    }

    /// <summary>Do-minimum plan: no production, no purchases, no sales from stock beyond what exists (none), mandatory
    /// maintenance at the start of every window; credit columns filled with the smallest borrowing.</summary>
    public static long[] DoMinimum(PlantV2 g)
    {
        // fixed columns (frozen production, firm purchase orders, maintenance calendar) are kept; everything else is the
        // minimum: no new production or purchases, no sales; stocks follow the flow balances exactly
        var v=new long[g.Columns];
        if(g.Fixed is not null)foreach(var (col,val) in g.Fixed)if(col<g.Columns)v[col]=val;
        bool fixedW=g.Fixed is not null&&Enumerable.Range(0,g.T).Any(t=>g.Fixed.ContainsKey(g.W(t)));
        if(!fixedW)for(int s=0;s+g.MaintWindow<=g.T;s+=g.MaintWindow)v[g.W(s)]=1;
        for(int p=0;p<g.P;p++)
        {
            long fg=g.InitFg?[p]??0;
            for(int t=0;t<g.T;t++)
            {
                fg+=v[g.X(p,t)];if(v[g.X(p,t)]>0)v[g.Y(p,t)]=1;v[g.F(p,t)]=fg;
                for(int c=0;c<g.C;c++){v[g.Z(p,c,t)]=0;v[g.U(p,c,t)]=g.Dem[p,c,t];}
            }
        }
        for(int m=0;m<g.Mat;m++)
        {
            long raw=g.InitRaw[m];
            for(int t=0;t<g.T;t++)
            {
                if(t>0)for(int s=0;s<g.V;s++)raw+=v[g.B(s,m,t-1)];
                for(int p=0;p<g.P;p++)raw-=g.Bom[p,m]*v[g.X(p,t)];
                v[g.Rw(m,t)]=raw;   // negative = infeasible: the exact check rejects it
            }
        }
        return g.WithDeviations(v);
    }

    /// <summary>Minimum-shortfall plan (phase 8): the plan that needs the least extra funding to keep the reserve (cash rows
    /// with a dominating penalty on the missing cash; it still sells stock and serves profitable orders, unlike doing
    /// nothing). Returned with its exact per-period shortfall. Never executable without a management decision.</summary>
    public static (long[] Plan,long[] Missing)? MinimumShortfall(JsonElement data,double seconds)
    {
        var (g,_,_,_)=FactoryIntake.Admit(data);if(g is null||g.CashHeadroom is null)return null;
        g.CashSlackPenalty=1000;var m=g.BuildModel();
        var r=ScaleBench.HighsBridge.Solve(m,false,seconds,1,interruptAt:seconds);
        if(r.X is not {} x)return null;
        var full=g.WithDeviations(x.Take(g.Columns).Select(v=>(long)Math.Round(v)).ToArray());   // exact borrowing and shortfall recomputed
        if(!SparseVerifier.Check(m,full,1).ExactFeasible)return null;
        return (full[..g.Columns],Enumerable.Range(0,g.T).Select(t=>full[g.SlackCol(t)]).ToArray());
    }

    /// <summary>Per-period cash missing below the reserve for a plan (after using the credit line): what management would
    /// have to provide (or decide otherwise) for that plan to be executable.</summary>
    public static (int Period,Q Missing)? Shortfall(FactoryData f,PlantV2 g,long[] full)
    {
        var fi=f.Finance!;var x=(long[])full.Clone();
        if(g.HasCredit)for(int t=0;t<g.T;t++)x[g.L(t)]=Math.Min(x[g.L(t)],fi.CreditLimit);
        var tr=Check(f,g,x);
        if(tr.Ok)return null;
        (int,Q)? worst=null;
        for(int t=0;t<tr.Balance.Count;t++){var miss=fi.Reserve-tr.Balance[t];if(miss>Q.Zero&&(worst is null||miss>worst.Value.Item2))worst=(t,miss);}
        return worst;
    }
}
