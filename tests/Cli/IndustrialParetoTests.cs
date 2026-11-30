using WowDi.IndustrialPlanning;
using WowDi.Research.Sparse;
using Xunit;

namespace WowDi.Cli.Tests;
public sealed class IndustrialParetoTests
{
    static readonly DateOnly D=new(2026,12,1);
    static ParetoSource Fixture(int demand=4, Q? limit=null)
    {
        var a=new Activity("dirty","purchase",D,4,[new("part","ea",D,1)],Integer:true,Costs:new(){{"raw",1}});
        var b=new Activity("clean","purchase",D,4,[new("part","ea",D,1)],Integer:true,Costs:new(){{"raw",3}});
        var c=new Activity("dominated","purchase",D,4,[new("part","ea",D,1)],Integer:true,Costs:new(){{"raw",4}});
        var duplicate=b with{Id="clean2"};
        var metric=new ImpactMetric("emissions","kg","synthetic",new(){{"dirty",4},{"clean",1},{"clean2",1},{"dominated",4}},limit);
        var quality=new ImpactMetric("quality","defect-equivalent","synthetic",new(){{"dirty",3},{"clean",1},{"clean2",1},{"dominated",3}});
        var m=new StudyData("wowdi.industrial-planning/1","demo","pareto","r1",[new("order","part","ea",D,demand,RevenuePerUnit:10)],"USD",new([a,b,c,duplicate],Metrics:[metric,quality]));
        return new("wowdi.industrial-pareto/1",m,["min-cost","min-metric:emissions"]);
    }
    static ParetoModel Read(ParetoSource s)=>ParetoModel.Read(StudyWire.Encode(s));
    static string Key(Q[] v)=>string.Join(",",v.Select(x=>x.ToString()));
    [Fact] public void CompleteFrontierIncludesEveryTradeoffButNotTiesOrDominatedPlans()
    {
        var m=Read(Fixture());var r=ParetoSolver.Solve(m);
        Assert.Equal("ProvenCompleteFrontier",r.Status);
        var v=r.Verdict!;
        Assert.Equal(new[]{"USD","kg"},v.Units);
        Assert.Equal(625,v.CheckedAssignments);
        var expected=Enumerable.Range(0,5).Select(i=>new Q[]{4+2*i,16-3*i}).Select(Key).Order().ToArray();
        Assert.Equal(expected,v.Points.Select(p=>Key(p.Values)).Order().ToArray());
        Assert.Equal(StudyWire.Encode(v),StudyWire.Encode(ParetoVerifier.Replay(m,r.Evidence!)));
        var p=r.Evidence!;
        Assert.Throws<StudyException>(()=>ParetoVerifier.Replay(m,p with{Points=p.Points[..^1]}));
        Assert.Throws<StudyException>(()=>ParetoVerifier.Replay(m,p with{Points=[p.Points[0],..p.Points[..^1]]}));
        Assert.Throws<StudyException>(()=>ParetoVerifier.Replay(m,p with{Points=[p.Points[0] with{Decisions=new(){{"activity|dominated",4}}},..p.Points[1..]]}));
        Assert.Throws<StudyException>(()=>ParetoVerifier.Replay(Read(Fixture(3)),p));
    }
    [Fact] public void NegativeNetCostFourObjectivesAndCaps()
    {
        var s=Fixture(limit:10) with{Objectives=["min-net-cost","min-metric:emissions","min-metric:quality","min-cost"]};
        var m=Read(s);var r=ParetoSolver.Solve(m);
        Assert.Equal("ProvenCompleteFrontier",r.Status);
        var expected=Enumerable.Range(2,3).Select(i=>new Q[]{4+2*i-40,16-3*i,12-2*i,4+2*i}).Select(Key).Order().ToArray();
        Assert.Equal(expected,r.Verdict!.Points.Select(p=>Key(p.Values)).Order().ToArray());
        Assert.Equal(new[]{"USD","kg","defect-equivalent","USD"},r.Verdict.Units);
        var p=r.Evidence!;
        Assert.Throws<StudyException>(()=>ParetoVerifier.Replay(m,p with{Points=[p.Points[0] with{Values=[0,0,0,0]},..p.Points[1..]]}));
    }
    [Fact] public void InfeasibleAndUnsupportedDomainsAreNotClaimedComplete()
    {
        var m=Read(Fixture(limit:3));var r=ParetoSolver.Solve(m);
        Assert.Equal("ProvenInfeasible",r.Status);Assert.Empty(r.Verdict!.Points);
        Assert.Equal(r.Status,ParetoVerifier.Replay(m,r.Evidence!).Status);
        Assert.Throws<StudyException>(()=>ParetoVerifier.Replay(Read(Fixture()),r.Evidence! with{SourceSha256=Read(Fixture()).Hash}));
        var s=Fixture();var plan=s.Model.Planning!;
        Assert.Throws<NotSupportedException>(()=>Read(s with{Model=s.Model with{Planning=plan with{Activities=[plan.Activities[0] with{Integer=false},..plan.Activities[1..]]}}}));
        Assert.Throws<StudyException>(()=>Read(s with{Objectives=["min-cost","min-cost"]}));
        using var c=new CancellationTokenSource();c.Cancel();
        Assert.Throws<OperationCanceledException>(()=>ParetoSolver.Solve(Read(s),30,c.Token));
    }
    [Fact] public void ParetoMatchesIndependentCartesianOracleOnSeededThreeObjectiveModels()
    {
        for(int seed=0;seed<24;seed++)
        {
            var rng=new Random(seed);var s=Fixture(3);var p=s.Model.Planning!;
            var a=p.Activities.Take(3).Select(x=>x with{Maximum=3,Costs=new(){{"raw",Q.Of(rng.Next(1,10),3)}}}).ToArray();
            var metrics=p.Metrics!.Select(x=>x with{Rates=a.ToDictionary(y=>y.Id,_=>Q.Of(rng.Next(0,9),2))}).ToArray();
            s=s with{Objectives=["min-cost","min-metric:emissions","min-metric:quality"],Model=s.Model with{Planning=p with{Activities=a,Metrics=metrics}}};
            var all=new List<Q[]>();
            for(int x=0;x<=3;x++)for(int y=0;y<=3;y++)
            {
                int z=3-x-y;if(z<0||z>3)continue;
                Q[] qty=[x,y,z];
                Q cost=Enumerable.Range(0,3).Aggregate(Q.Zero,(sum,i)=>sum+qty[i]*a[i].Costs!["raw"]);
                all.Add([cost,..metrics.Select(m=>Enumerable.Range(0,3).Aggregate(Q.Zero,(sum,i)=>sum+qty[i]*m.Rates[a[i].Id]))]);
            }
            var expected=all.Where(v=>!all.Any(u=>u.Zip(v,(l,r)=>l<=r).All(x=>x)&&u.Zip(v,(l,r)=>l<r).Any(x=>x))).Select(Key).Distinct().Order().ToArray();
            var actual=ParetoSolver.Solve(Read(s));
            Assert.Equal("ProvenCompleteFrontier",actual.Status);
            Assert.Equal(expected,actual.Verdict!.Points.Select(p=>Key(p.Values)).Order().ToArray());
        }
    }
}
