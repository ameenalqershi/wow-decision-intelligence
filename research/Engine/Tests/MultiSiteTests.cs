using System.Text.Json;
using WowDi.Research.Engine;
using WowDi.Research.Sparse;
using Xunit;

namespace WowDi.Research.Engine.Tests;

/// <summary>Multi-site company: the independent verifier and the exact model agree; a plant outage moves production to
/// other plants; the company-wide plan is never worse than sites deciding alone and every site's cost is accounted.</summary>
public sealed class MultiSiteTests
{
    private static readonly StandaloneEngine E=new(Path.Combine(Path.GetTempPath(),"wowdi-ms-unused"));
    private static (FamilyRun Run,MultiSite M) Solve(MultiSiteData d,double budget=3)
    {
        var el=JsonSerializer.SerializeToElement(d,Json.Options);
        var req=new DecisionRequest("wowdi.engine.request/1","ms","multisite",new(WowDi.Research.Families.RequiredEvidence.ExactFeasible,budget,1,1024),el,Manifests.Synthetic("multisite",el));
        Assert.Null(E.Precheck(JsonSerializer.SerializeToUtf8Bytes(req,Json.Options),out _));
        return (E.Execute(req,false,(_,_)=>{}).Run,new MultiSite(d));
    }
    private static long[] Plan(FamilyRun r)=>r.Candidate!.Value.GetProperty("columns").Deserialize<long[]>()!;

    [Fact]
    public void Verifier_and_exact_model_agree_on_valid_and_damaged_plans()
    {
        int agreeValid=0,agreeInvalid=0;
        for(int s=0;s<40;s++)
        {
            var m=new MultiSite(MultiSiteHandler.Generate(s));var model=m.Build();var r=new Random(s);
            var plans=new List<long[]>{m.LocalRule()};
            var mip=ScaleBench.HighsBridge.Solve(model,false,2,1);if(mip.X is {} x)plans.Add(x.Select(v=>(long)Math.Round(v)).ToArray());
            foreach(var p0 in plans.ToList()){var p=(long[])p0.Clone();var k=r.Next(p.Length);p[k]+=1+r.Next(5);plans.Add(p);}   // damaged copies
            foreach(var p in plans)
            {
                bool v=MultiSiteVerifier.Check(m,p).Valid,e=SparseVerifier.Check(model,p,1).ExactFeasible;
                Assert.True(v==e,$"seed {s}: verifier {v} vs model {e}: {MultiSiteVerifier.Check(m,p).Detail}");
                if(v)agreeValid++;else agreeInvalid++;
            }
        }
        Assert.True(agreeValid>40&&agreeInvalid>20,$"{agreeValid} valid, {agreeInvalid} invalid");
    }

    [Fact]
    public void Company_plan_is_never_worse_than_local_decisions_and_costs_add_up()
    {
        for(int s=0;s<8;s++)
        {
            var d=MultiSiteHandler.Generate(100+s);var (run,m)=Solve(d);
            Assert.True(run.Found&&run.ExactValid,run.Detail);
            var mine=MultiSiteVerifier.Check(m,Plan(run));var local=MultiSiteVerifier.Check(m,m.LocalRule());
            Assert.True(mine.Valid&&local.Valid);Assert.True(mine.Objective<=local.Objective);
            Assert.Equal(mine.SiteCost.Values.Sum(),d.Sites.Sum(x=>mine.SiteCost[x.Id]));   // every site accounted
            Assert.True(mine.SiteCost.Values.Sum()<=d.CentralBudget&&d.Sites.All(x=>mine.SiteCost[x.Id]<=x.Budget));
            if(run.Bound is {} b)Assert.True(b<=run.Objective);
        }
    }

    [Fact]
    public void A_plant_outage_moves_production_to_the_other_plants()
    {
        var normal=MultiSiteHandler.Generate(7,sites:3);var outage=MultiSiteHandler.Generate(7,sites:3,outageSite:0);
        var (rn,mn)=Solve(normal);var (ro,mo)=Solve(outage);var xo=Plan(ro);
        for(int p=0;p<mo.P;p++)for(int t=mo.T/2;t<mo.T;t++)Assert.Equal(0,xo[mo.X(0,p,t)]);     // nothing produced at the failed plant
        Assert.True(ro.Objective>=rn.Objective);                                                // an outage cannot make the company better off
        // the other plants keep producing during the outage (how much is an economic decision: lost sales may be cheaper)
        Assert.True(Enumerable.Range(1,mo.S-1).Sum(s=>Enumerable.Range(0,mo.P).Sum(p=>Enumerable.Range(mo.T/2,mo.T-mo.T/2).Sum(t=>xo[mo.X(s,p,t)])))>0);
        Assert.True(MultiSiteVerifier.Check(mo,xo).Valid);_=mn;
    }

    [Fact]
    public void Inconsistent_company_data_is_rejected()
    {
        var d=MultiSiteHandler.Generate(1);
        List<string> Why(MultiSiteData x){var el=JsonSerializer.SerializeToElement(x,Json.Options);var (run,_)=E.Execute(new("wowdi.engine.request/1","r","multisite",new(),el,Manifests.Synthetic("multisite",el)),false,(_,_)=>{});return run.Rejections;}
        Assert.NotEmpty(Why(d with{Lanes=[..d.Lanes,d.Lanes[0]]}));                                             // duplicate lane
        Assert.NotEmpty(Why(d with{Demand=[..d.Demand,d.Demand[0] with{Customer="nobody"}]}));                    // unknown customer
        Assert.NotEmpty(Why(d with{Sites=[d.Sites[0] with{Hours=d.Sites[0].Hours.Skip(1).ToList()},..d.Sites.Skip(1)]}));   // wrong periods
        Assert.NotEmpty(Why(d with{CentralBudget=-1}));
    }
}
