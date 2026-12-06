using System.Numerics;
using System.Text.Json;
using WowDi.Research.Decomposition;
using WowDi.Research.Engine;
using WowDi.Research.Sparse;
using Xunit;

namespace WowDi.Research.Engine.Tests;

/// <summary>Phase 9 independent financial audit: the ledger reference, the engine's cash verifier and the model's cash
/// rows must agree on every plan; on tiny factories exhaustive search decides the truth (optimum, feasibility) and every
/// infeasibility certificate is checked against ALL plans; stressed data (late customers, failing suppliers, price and
/// demand changes) is re-decided and re-audited.</summary>
public sealed class FinanceAuditTests
{
    private static readonly StandaloneEngine E=new(Path.Combine(Path.GetTempPath(),"wowdi-audit-unused"));
    private static (PlantV2 G,FactoryData F,SparseModel M) Admit(FactoryData fd){var (g,f,err,_)=FactoryIntake.Admit(JsonSerializer.SerializeToElement(fd,Json.Options));Assert.True(g is not null,string.Join(";",err));return (g!,f!,g!.BuildModel());}

    [Fact]
    public void Reference_engine_verifier_and_model_rows_agree_including_closing_balances()
    {
        int liquid=0,illiquid=0;
        for(int s=0;s<300;s++)
        {
            var fd=FinanceScenarios.Make(20000+s);var (g,f,m)=Admit(fd);
            var (gp,_,mp)=Admit(fd with{Finance=null});
            var r=new Random(s);
            foreach(var basePlan in new[]{g.Baseline("siloed"),Liquidity.DoMinimum(g)[..g.Columns]})
            {
                if(!SparseVerifier.Check(mp,basePlan,1).ExactFeasible)continue;
                var x=g.WithDeviations(basePlan);
                var refr=FinanceReference.Run(f,g,x);var chk=Liquidity.Check(f,g,x);var rows=SparseVerifier.Check(m,x,1).ExactFeasible;
                Assert.True(refr.Ok==chk.Ok&&chk.Ok==rows,$"seed {s} ({f.Finance!.Timing}): reference {refr.Ok} ({refr.Detail}), verifier {chk.Ok} ({chk.Detail}), model rows {rows}");
                if(refr.Ok)
                {
                    for(int t=0;t<f.Periods;t++)Assert.Equal(chk.Balance[t]*Q.Of(10000),Q.Of(refr.EndBalanceTimes10000[t],System.Numerics.BigInteger.One));   // identical closing balances
                    liquid++;
                }
                else illiquid++;
            }
        }
        Assert.True(liquid>50&&illiquid>50,$"liquid {liquid}, illiquid {illiquid}");
    }

    /// <summary>Tiny factory (1 product, 1 material, 1 supplier, 1 customer, 3 periods) with random finance; every plan
    /// is enumerated (production, purchases, sales, maintenance period) and judged by the exact model (operations) plus
    /// the ledger reference (cash).</summary>
    private static FactoryData Tiny(int seed)
    {
        var r=new Random(seed);int T=3;
        var dem=Enumerable.Range(0,T).Select(t=>(long)r.Next(4)).ToArray();
        var prod=new ProductRow("P0",3+r.Next(4),r.Next(6),1,r.Next(12),1,0,8+r.Next(14),1,new Dictionary<string,long>{["M0"]=1});
        var fin=new FinanceRow(r.Next(60),r.Next(40),r.Next(2),r.Next(3),
            Enumerable.Range(0,T).Select(_=>(long)r.Next(8)).ToList(),Enumerable.Range(0,T).Select(_=>(long)r.Next(4)).ToList(),Enumerable.Range(0,T).Select(_=>r.Next(4)==0?(long)r.Next(30):0).ToList(),
            Enumerable.Range(0,T).Select(t=>t==0?(long)r.Next(10):0).ToList(),Enumerable.Range(0,T).Select(t=>t==0?(long)r.Next(15):0).ToList(),
            r.Next(2)==0?0:r.Next(25),r.Next(0,800),0,r.Next(2)==0?"end-of-period":"outflows-first");
        var srcs=FactoryIntake.RequiredSources.Append("finance").ToDictionary(k=>k,k=>"synthetic tiny "+k);
        return new FactoryData("SAR",new("unit","hour","kWh"),T,[prod],[new MaterialRow("M0",1,r.Next(4))],
            [new SupplierOfferRow("S0","M0",Enumerable.Range(0,T).Select(_=>(long)(1+r.Next(4))).ToList(),Enumerable.Repeat(3L,T).ToList())],
            [new CustomerRow("C0",r.Next(3))],Enumerable.Range(0,T).Where(t=>dem[t]>0).Select(t=>new DemandRow("P0","C0",t,dem[t],"actual","order book")).ToList(),
            Enumerable.Repeat(3L,T).ToList(),new(1,5,0),Enumerable.Repeat(3L,T).ToList(),Enumerable.Repeat(1L,T).ToList(),Enumerable.Repeat(100L,T).ToList(),new(T,0,r.Next(6)),null,srcs,fin);
    }

    private static (Q? Best,int Feasible) Exhaust(FactoryData f,PlantV2 g,SparseModel m)
    {
        Q? best=null;int feasible=0;int T=f.Periods;long dem(int t)=>f.Demand.Where(d=>d.Period==t).Sum(d=>d.Quantity);
        var init=f.Materials[0].InitialStock;
        for(int mw=0;mw<T;mw++)for(int xs=0;xs<64;xs++)for(int bs=0;bs<16;bs++)
        {
            var xv=new[]{xs%4,xs/4%4,xs/16%4};var bv=new[]{bs%4,bs/4%4,0};
            long raw=init;bool ok=true;var rawT=new long[T];
            for(int t=0;t<T&&ok;t++){if(t>0)raw+=bv[t-1];raw-=xv[t];if(raw<0)ok=false;rawT[t]=raw;}
            if(!ok)continue;
            // sales: every feasible sequence (z_t <= demand_t, stock never negative)
            foreach(var zv in Sales(xv,T,dem))
            {
                var v=new long[g.Columns];long fg=0;
                for(int t=0;t<T;t++)
                {
                    v[g.X(0,t)]=xv[t];v[g.Y(0,t)]=xv[t]>0?1:0;fg+=xv[t]-zv[t];v[g.F(0,t)]=fg;v[g.Z(0,0,t)]=zv[t];v[g.U(0,0,t)]=dem(t)-zv[t];
                    v[g.Rw(0,t)]=rawT[t];v[g.B(0,0,t)]=bv[t];v[g.W(t)]=t==mw?1:0;
                }
                var full=g.WithDeviations(v);
                var c=SparseVerifier.Check(m,full,1);var cash=FinanceReference.Run(f,g,full);
                if(c.ExactFeasible!=cash.Ok)
                {   // the model may reject for operational reasons the cash reference does not see: re-check operations alone
                    var (gp,_,mp)=Admit(f with{Finance=null});
                    if(SparseVerifier.Check(mp,v,1).ExactFeasible)Assert.Fail($"model and ledger disagree on an operationally feasible plan: model {c.ExactFeasible}, ledger {cash.Ok} ({cash.Detail})");
                }
                if(!c.ExactFeasible)continue;
                feasible++;if(best is null||c.Objective<best)best=c.Objective;
            }
        }
        return (best,feasible);
        static IEnumerable<long[]> Sales(int[] x,int T,Func<int,long> dem)
        {
            IEnumerable<long[]> Rec(int t,long fg,long[] acc)
            {
                if(t==T){yield return (long[])acc.Clone();yield break;}
                for(long z=0;z<=Math.Min(dem(t),fg+x[t]);z++){acc[t]=z;foreach(var r in Rec(t+1,fg+x[t]-z,acc))yield return r;}
            }
            return Rec(0,0,new long[T]);
        }
    }

    [Fact]
    public void Exhaustive_search_confirms_optimum_feasibility_and_every_infeasibility_certificate()
    {
        int plans=0,certs=0,abstained=0,optimal=0;
        for(int s=0;s<40;s++)
        {
            var fd=Tiny(s);var (g,f,m)=Admit(fd);var (best,feasible)=Exhaust(f,g,m);
            var req=FinanceScenarios.Request(fd,"tiny"+s,3);
            var (run,_)=E.Execute(req,false,(_,_)=>{});
            if(run.ProvenInfeasible){certs++;Assert.True(feasible==0,$"seed {s}: infeasibility certified but {feasible} plans are feasible");}
            if(run.Found&&run.ExactValid)
            {
                plans++;Assert.True(feasible>0);
                var x=run.Candidate!.Value.GetProperty("columns").Deserialize<long[]>()!;
                Assert.True(FinanceReference.Run(f,g,x).Ok,$"seed {s}: accepted plan fails the ledger");
                Assert.True(run.Objective<=(long)best!.Value.Floor()+0,$"seed {s}: engine {run.Objective} worse than optimum {best}");
                if(run.Objective==(long)best!.Value.Floor())optimal++;
            }
            if(!run.Found&&!run.ProvenInfeasible){abstained++;Assert.True(feasible==0,$"seed {s}: abstained although {feasible} feasible plans exist (missed)");}
        }
        Assert.True(plans>5&&certs+abstained>3,$"plans {plans}, certificates {certs}, abstentions {abstained}");
        Assert.Equal(plans,optimal);
    }

    [Fact]
    public void Stressed_data_late_customers_failing_suppliers_price_and_demand_changes_are_re_decided_and_re_audited()
    {
        int checkedPlans=0;
        for(int s=0;s<40;s++)
        {
            var b=FinanceScenarios.Make(30000+s);var fi=b.Finance!;
            var variants=new[]
            {
                b with{Finance=fi with{CustomerCollectionDelay=Math.Min(b.Periods,fi.CustomerCollectionDelay+2)}},                          // customers pay late
                b with{Offers=b.Offers.Select((o,i)=>i==0?o with{Capacity=o.Capacity.Select((c,t)=>t>=1?0L:c).ToList()}:o).ToList()},           // a supplier fails
                b with{Offers=b.Offers.Select(o=>o with{Price=o.Price.Select(p=>p*13/10).ToList()}).ToList()},                                // prices +30 %
                b with{Demand=b.Demand.Select(d=>d with{Quantity=d.Quantity*13/10}).ToList()},                                                // demand +30 %
            };
            foreach(var v in variants)
            {
                var (run,_)=E.Execute(FinanceScenarios.Request(v,"st"+s,1),false,(_,_)=>{});
                var (g,f,_)=Admit(v);
                if(run.Found&&run.ExactValid){checkedPlans++;Assert.True(FinanceReference.Run(f,g,run.Candidate!.Value.GetProperty("columns").Deserialize<long[]>()!).Ok,$"seed {s}: stressed plan fails the ledger");}
                if(run.ProvenInfeasible){Assert.False(FinanceReference.Run(f,g,Liquidity.DoMinimum(g)).Ok);Assert.False(FinanceReference.Run(f,g,g.WithDeviations(g.Baseline("siloed"))).Ok);}
            }
        }
        Assert.True(checkedPlans>30,$"only {checkedPlans} stressed plans audited");
    }

    [Fact]
    public void Timing_must_be_stated_and_outflows_first_is_stricter()
    {
        var fd=FinanceScenarios.Make(42);
        var (run,_)=E.Execute(FinanceScenarios.Request(fd with{Finance=fd.Finance! with{Timing=null}},"t"),false,(_,_)=>{});
        Assert.Contains(run.Rejections,w=>w.Contains("finance.timing must be stated",StringComparison.Ordinal));
        // a plan liquid when netting at period end can fail when payments leave first: never the other way round
        int stricter=0;
        for(int s=0;s<200;s++)
        {
            var b=FinanceScenarios.Make(40000+s);
            var (g1,f1,_)=Admit(b with{Finance=b.Finance! with{Timing="end-of-period"}});var (g2,f2,_)=Admit(b with{Finance=b.Finance! with{Timing="outflows-first"}});
            var p=g1.Baseline("siloed");bool e=FinanceReference.Run(f1,g1,g1.WithDeviations(p)).Ok,o=FinanceReference.Run(f2,g2,g2.WithDeviations(p)).Ok;
            Assert.False(o&&!e,$"seed {s}: liquid with payments first but not at period end");
            if(e&&!o)stricter++;
        }
        Assert.True(stricter>0,"the intra-period timing never mattered in 200 scenarios");
    }
}
