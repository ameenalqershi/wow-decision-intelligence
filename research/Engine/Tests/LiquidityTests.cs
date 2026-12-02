using System.Text.Json;
using WowDi.Research.Decomposition;
using WowDi.Research.Engine;
using WowDi.Research.Sparse;
using Xunit;

namespace WowDi.Research.Engine.Tests;

/// <summary>Phase 8 liquidity protection: no accepted plan may let cash fall below the reserve in any period; fallbacks
/// obey the same limits; infeasibility is claimed only with a certificate; otherwise the engine abstains and explains.</summary>
public sealed class LiquidityTests
{
    private static readonly StandaloneEngine E=new(Path.Combine(Path.GetTempPath(),"wowdi-liq-unused"));

    [Fact]
    public void Scenario_sweep_never_accepts_an_illiquid_plan()
    {
        var outs=Enumerable.Range(1000,60).Select(s=>FinanceScenarios.Run(E,s,0.5)).ToList();
        Assert.All(outs,o=>Assert.True(o.Violations.Count==0,$"seed {o.Seed}: {string.Join("; ",o.Violations)}"));
        Assert.Contains(outs,o=>o.Verdict=="Plan");Assert.Contains(outs,o=>o.Verdict=="ProvenInfeasible");
        Assert.Contains(outs,o=>o.Verdict=="Plan"&&!o.RulePlanLiquid);   // the rule plan would break the reserve; a liquid plan was found
    }

    /// <summary>Two independent implementations must agree: the model's cumulative cash rows (with borrowing) and the
    /// period-by-period cash-flow verifier written from the request data.</summary>
    [Fact]
    public void Model_cash_rows_and_independent_cash_flow_verifier_agree()
    {
        int agreeLiquid=0,agreeIlliquid=0;
        for(int s=0;s<200;s++)
        {
            var fd=FinanceScenarios.Make(5000+s);var el=JsonSerializer.SerializeToElement(fd,Json.Options);
            var (g,f,err,_)=FactoryIntake.Admit(el);Assert.True(g is not null,string.Join(";",err));
            var (gPlain,_,_,_)=FactoryIntake.Admit(JsonSerializer.SerializeToElement(fd with{Finance=null},Json.Options));
            var mFin=g!.BuildModel();var mPlain=gPlain!.BuildModel();
            var r=new Random(s);
            foreach(var basePlan in new[]{g.Baseline("siloed"),Liquidity.DoMinimum(g)[..g.Columns],Scale(g.Baseline("siloed"),g,r)})
            {
                if(!SparseVerifier.Check(mPlain,basePlan,1).ExactFeasible)continue;   // compare only on plans feasible apart from cash
                var x=g.WithDeviations(basePlan);
                bool rows=SparseVerifier.Check(mFin,x,1).ExactFeasible,cash=Liquidity.Check(f!,g,x).Ok;
                Assert.True(rows==cash,$"seed {5000+s}: model rows say {rows}, verifier says {cash}: {Liquidity.Check(f!,g,x).Detail}");
                if(cash)agreeLiquid++;else agreeIlliquid++;
            }
        }
        Assert.True(agreeLiquid>20&&agreeIlliquid>20,$"liquid {agreeLiquid}, illiquid {agreeIlliquid}");
    }
    /// <summary>Halve production and purchases of a rule plan (still feasible: less is sold, the rest is lost sales).</summary>
    private static long[] Scale(long[] v,PlantV2 g,Random r)
    {
        var x=(long[])v.Clone();int k=1+r.Next(3);
        for(int p=0;p<g.P;p++)for(int t=0;t<g.T;t++){x[g.X(p,t)]/=k;}
        // recompute the dependent columns consistently: stock, sales, lost sales, raw stock (purchases scaled too)
        for(int v2=0;v2<g.V;v2++)for(int m=0;m<g.Mat;m++)for(int t=0;t<g.T;t++)x[g.B(v2,m,t)]/=k;
        for(int m=0;m<g.Mat;m++){long raw=g.InitRaw[m];for(int t=0;t<g.T;t++){if(t>0)for(int v2=0;v2<g.V;v2++)raw+=x[g.B(v2,m,t-1)];for(int p=0;p<g.P;p++)raw-=g.Bom[p,m]*x[g.X(p,t)];x[g.Rw(m,t)]=raw;}}
        for(int p=0;p<g.P;p++){long fg=0;for(int t=0;t<g.T;t++){fg+=x[g.X(p,t)];for(int c=0;c<g.C;c++){var z=Math.Min(fg,Math.Min(x[g.Z(p,c,t)],g.Dem[p,c,t]));x[g.Z(p,c,t)]=z;x[g.U(p,c,t)]=g.Dem[p,c,t]-z;fg-=z;}x[g.F(p,t)]=fg;}}
        for(int p=0;p<g.P;p++)for(int t=0;t<g.T;t++)if(x[g.X(p,t)]==0)x[g.Y(p,t)]=0;
        return x;
    }

    [Fact]
    public void Tampered_borrowing_or_cash_is_rejected_by_the_supervisor_check()
    {
        var h=(IRecoverableHandler)E.Handler("factory")!;
        var o=Enumerable.Range(2000,80).Select(s=>(s,fd:FinanceScenarios.Make(s))).First(z=>
        {var (g,f,_,_)=FactoryIntake.Admit(JsonSerializer.SerializeToElement(z.fd,Json.Options));var x=g!.WithDeviations(g.Baseline("siloed"));
         return g.HasCredit&&Liquidity.Check(f!,g,x).Ok&&x.Skip(g.Columns).Any(v=>v>0);});
        var req=FinanceScenarios.Request(o.fd,"tamper");var (g2,_,_,_)=FactoryIntake.Admit(req.Data);
        var good=g2!.WithDeviations(g2.Baseline("siloed"));
        Assert.True(h.CheckPlan(req.Data,JsonSerializer.SerializeToElement(new{columns=good})).Valid);
        var over=(long[])good.Clone();over[g2.L(0)]=o.fd.Finance!.CreditLimit+1;                         // borrowing above the credit line
        Assert.False(h.CheckPlan(req.Data,JsonSerializer.SerializeToElement(new{columns=over})).Valid);
        var noLoan=(long[])good.Clone();for(int t=0;t<g2.T;t++)noLoan[g2.L(t)]=0;                          // needed borrowing removed: cash below reserve
        Assert.False(h.CheckPlan(req.Data,JsonSerializer.SerializeToElement(new{columns=noLoan})).Valid);
    }

    [Fact]
    public void Infeasibility_certificate_is_sound_and_abstention_explains_management_options()
    {
        int certs=0,abst=0;
        for(int s=3000;s<3080;s++)
        {
            var fd=FinanceScenarios.Make(s);var cert=Liquidity.ObligationBound(fd);
            var (g,f,_,_)=FactoryIntake.Admit(JsonSerializer.SerializeToElement(fd,Json.Options));
            if(cert is not null)
            {   // soundness: neither the rule plan nor the do-minimum plan (nor any other) can be liquid
                certs++;Assert.False(Liquidity.Check(f!,g!,g!.WithDeviations(g.Baseline("siloed"))).Ok);Assert.False(Liquidity.Check(f!,g,Liquidity.DoMinimum(g)).Ok);
                Assert.True(cert.UpperBound<cert.Reserve);
            }
            var (run,_)=E.Execute(FinanceScenarios.Request(fd,"c"+s,0.5),false,(_,_)=>{});
            if(!run.Found){abst++;Assert.Contains("management",run.Detail);Assert.Equal(cert is not null,run.ProvenInfeasible);}
        }
        Assert.True(certs>0&&abst>certs,$"certificates {certs}, abstentions {abst}");
    }

    [Fact]
    public void Finance_data_is_validated_and_must_be_declared()
    {
        var fd=FinanceScenarios.Make(7);
        string[] Why(FactoryData d){var r=FinanceScenarios.Request(d,"v");var res=E.Precheck(JsonSerializer.SerializeToUtf8Bytes(r,Json.Options),out var pre);
            if(res is not null)return [..res.Rejections];var (run,_)=E.Execute(pre!,false,(_,_)=>{});return run.Accepted?[]:[..run.Rejections];}
        Assert.Contains(Why(fd with{Finance=fd.Finance! with{Reserve=-1}}),w=>w.Contains("reserve",StringComparison.Ordinal));
        Assert.Contains(Why(fd with{Finance=fd.Finance! with{Payroll=fd.Finance.Payroll.Skip(1).ToList()}}),w=>w.Contains("finance.payroll",StringComparison.Ordinal));
        Assert.Contains(Why(fd with{Finance=fd.Finance! with{CreditRateBp=20000}}),w=>w.Contains("rates",StringComparison.Ordinal));
        Assert.Contains(Why(fd with{Finance=fd.Finance! with{CustomerCollectionDelay=99}}),w=>w.Contains("delays",StringComparison.Ordinal));
        Assert.Contains(Why(fd with{Sources=fd.Sources.Where(kv=>kv.Key!="finance").ToDictionary()}),w=>w.Contains("sources.finance",StringComparison.Ordinal));
        // the manifest must declare the finance table
        var r=FinanceScenarios.Request(fd,"m");var m=r.Manifest!;
        var noTable=r with{Manifest=m with{Tables=m.Tables.Where(kv=>kv.Key!="finance").ToDictionary()}};
        var res=E.Precheck(JsonSerializer.SerializeToUtf8Bytes(noTable,Json.Options),out _);
        Assert.NotNull(res);Assert.Contains(res!.Rejections,w=>w.Contains("manifest.tables.finance",StringComparison.Ordinal));
    }

    [Fact]
    public void Minimum_shortfall_plan_never_needs_more_funding_than_doing_nothing()
    {
        int compared=0;
        for(int seed=6000;seed<6060&&compared<12;seed++)
        {
            var fd=FinanceScenarios.Make(seed);var el=JsonSerializer.SerializeToElement(fd,Json.Options);
            var (g,f,_,_)=FactoryIntake.Admit(el);
            if(Liquidity.Check(f!,g!,Liquidity.DoMinimum(g!)).Ok)continue;   // only cases where even doing nothing breaks the reserve
            var ms=Liquidity.MinimumShortfall(el,5);if(ms is null)continue;
            var dm=Liquidity.Shortfall(f!,g!,Liquidity.DoMinimum(g!));
            long dmMax=dm is {} d?(long)Math.Ceiling(d.Missing.ToDouble()):0;
            // first-period shortfall of doing nothing vs the least-shortfall plan's worst period (the latter may spread it)
            Assert.True(ms.Value.Missing.Sum()<=Enumerable.Range(0,g!.T).Sum(t=>Math.Max(0,g.CashOutUpTo(Liquidity.DoMinimum(g)[..g.Columns],t)-g.CashHeadroom!.Value))+1,
                $"seed {seed}: least-shortfall plan needs more than doing nothing");
            compared++;_=dmMax;
        }
        Assert.True(compared>=5,$"only {compared} illiquid scenarios compared");
    }
}
