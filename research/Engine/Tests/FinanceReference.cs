using System.Numerics;
using WowDi.Research.Decomposition;
using WowDi.Research.Engine;

namespace WowDi.Research.Engine.Tests;

/// <summary>Independent financial reference (phase 9) — deliberately NOT a copy of Liquidity.Check or of the model rows.
/// It turns a plan into a ledger of dated cash events (what leaves or enters the till, when, why), with explicit
/// settlement order inside a period, then replays the ledger with exact rational arithmetic (interest in basis points as
/// BigInteger numerators over 10,000). Every amount is taken from the request data (prices, rates, terms), never from the
/// model's cost arrays.</summary>
public static class FinanceReference
{
    public enum Phase{StartOfPeriodBorrowing=0,Payment=1,Receipt=2}
    public sealed record Event(int Period,Phase Phase,BigInteger AmountTimes10000,string What);
    public sealed record Replay(bool Ok,string Detail,BigInteger[] EndBalanceTimes10000,BigInteger LowestTimes10000);

    public static List<Event> Ledger(FactoryData f,PlantV2 g,long[] x)
    {
        var fi=f.Finance!;var ev=new List<Event>();int T=f.Periods;const int K=10000;
        void Pay(int t,BigInteger a,string w){if(a!=0&&t<T)ev.Add(new(t,Phase.Payment,a*K,w));}
        void Get(int t,BigInteger a,string w){if(a!=0&&t<T)ev.Add(new(t,Phase.Receipt,a*K,w));}
        var suppliers=f.Offers.Select(o=>o.Supplier).Distinct(StringComparer.Ordinal).ToList();
        for(int t=0;t<T;t++)
        {
            Pay(t,fi.Payroll[t],"payroll");Pay(t,fi.FixedExpenses[t],"fixed expenses");Pay(t,fi.Commitments[t],"commitments");Pay(t,fi.ExistingPayables[t],"existing payables");
            Get(t,fi.ScheduledCollections[t],"scheduled collections");
            for(int p=0;p<f.Products.Count;p++)
            {
                var pr=f.Products[p];BigInteger made=x[g.X(p,t)];
                Pay(t,made*pr.UnitCost,"production "+pr.Id);Pay(t,made*pr.Kwh*f.EnergyPrice[t],"energy "+pr.Id);
                Pay(t,(BigInteger)x[g.Y(p,t)]*pr.SetupCost,"setup "+pr.Id);Pay(t,(BigInteger)x[g.F(p,t)]*pr.Holding,"storage "+pr.Id);
                for(int c=0;c<f.Customers.Count;c++)
                {
                    BigInteger sold=x[g.Z(p,c,t)];
                    Pay(t,sold*f.Customers[c].TransportCost,"transport "+pr.Id);
                    Get(t+fi.CustomerCollectionDelay,sold*pr.Revenue,"sales of period "+t);   // paid after the customer's terms
                }
            }
            for(int m=0;m<f.Materials.Count;m++)Pay(t,(BigInteger)x[g.Rw(m,t)]*f.Materials[m].Holding,"raw storage "+f.Materials[m].Id);
            foreach(var o in f.Offers)
            {
                int v=suppliers.IndexOf(o.Supplier),m=f.Materials.ToList().FindIndex(z=>z.Id==o.Material);
                Pay(t+fi.SupplierPaymentDelay,(BigInteger)x[g.B(v,m,t)]*o.Price[t],"purchase of period "+t);   // after the supplier's terms
            }
            Pay(t,(BigInteger)x[g.O(t)]*f.Overtime.CostPerShift,"overtime");Pay(t,(BigInteger)x[g.W(t)]*f.Maintenance.Cost,"maintenance");
        }
        if(g.HasCredit)
            for(int t=0;t<T;t++)
            {
                BigInteger cur=x[g.L(t)],prev=t>0?x[g.L(t-1)]:0;
                if(cur!=prev)ev.Add(new(t,Phase.StartOfPeriodBorrowing,(cur-prev)*K,"borrowing change"));   // negative = repayment
                if(t>0&&prev!=0)ev.Add(new(t,Phase.Payment,prev*fi.CreditRateBp,"interest"));                     // already scaled by 1/10000
            }
        return ev;
    }

    /// <summary>Replays the ledger. outflows-first: inside a period borrowing comes first, then all payments, then all receipts
    /// — the reserve must hold at every step. end-of-period: only the closing balance of each period is checked.</summary>
    public static Replay Run(FactoryData f,PlantV2 g,long[] x)
    {
        var fi=f.Finance!;int T=f.Periods;
        for(int t=0;t<T&&g.HasCredit;t++)if(x[g.L(t)]<0||x[g.L(t)]>fi.CreditLimit)return new(false,$"borrowing outside 0..{fi.CreditLimit} in period {t}",[],0);
        var ev=Ledger(f,g,x);BigInteger bal=(BigInteger)fi.OpeningCash*10000,reserve=(BigInteger)fi.Reserve*10000,lowest=bal;var ends=new BigInteger[T];
        bool stepwise=fi.Timing=="outflows-first";
        for(int t=0;t<T;t++)
        {
            foreach(var e in ev.Where(e=>e.Period==t).OrderBy(e=>e.Phase))
            {
                bal+=e.Phase==Phase.Payment?-e.AmountTimes10000:e.AmountTimes10000;
                if(stepwise&&e.Phase==Phase.Payment){lowest=BigInteger.Min(lowest,bal);}
            }
            if(stepwise)
            {   // lowest point of the period = after the last payment, before the first receipt
                var afterPayments=ends.Length>0?(t>0?ends[t-1]:(BigInteger)fi.OpeningCash*10000):0;
                foreach(var e in ev.Where(e=>e.Period==t&&e.Phase!=Phase.Receipt))afterPayments+=e.Phase==Phase.Payment?-e.AmountTimes10000:e.AmountTimes10000;
                if(afterPayments<reserve)return new(false,$"period {t}: {afterPayments}/10000 after payments, below the reserve",ends,afterPayments);
            }
            ends[t]=bal;lowest=BigInteger.Min(lowest,bal);
            if(bal<reserve)return new(false,$"period {t}: closing balance {bal}/10000 below the reserve",ends,lowest);
        }
        return new(true,"ok",ends,lowest);
    }
}
