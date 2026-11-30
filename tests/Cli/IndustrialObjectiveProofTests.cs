using WowDi.IndustrialPlanning;
using WowDi.Research.Sparse;
using Xunit;
namespace WowDi.Cli.Tests;
public sealed class IndustrialObjectiveProofTests
{
    static readonly DateOnly D=new(2026,12,1);
    static StudyData Model(int max,bool mixed=false,bool soft=false,bool only=false)
    {
        var pack=new Activity("pack","purchase",D,max,[new("part","ea",D,2)],Integer:true,Costs:new(){{"raw",1}});
        var each=new Activity("each","purchase",D,max,[new("part","ea",D,1)],Integer:!mixed,Costs:new(){{"raw",3}});
        var acts=only?new[]{pack}:new[]{pack,each};
        var metrics=new[]{new ImpactMetric("emissions","kg","synthetic",acts.ToDictionary(a=>a.Id,a=>a.Id=="pack"?Q.One:Q.Of(3)),5)};
        return new("wowdi.industrial-planning/1","demo","objective-tree","r1",
            [new("order","part","ea",D,3,MinimumDelivery:soft?0:null,ShortfallPenalty:soft?1:null,RevenuePerUnit:10)],"USD",
            new(acts,Metrics:metrics));
    }
    static IndustrialStudy Read(StudyData d)=>IndustrialStudy.Read(StudyWire.Encode(d));
    [Theory]
    [InlineData(3,false,"min-cost",4,"finite-integer-enumeration")]
    [InlineData(3,false,"min-net-cost",-26,"finite-integer-enumeration")]
    [InlineData(3,false,"min-metric:emissions",4,"finite-integer-enumeration")]
    [InlineData(1000,true,"min-net-cost",-26,"exact-integer-branch-tree")]
    [InlineData(1000,true,"min-metric:emissions",4,"exact-integer-branch-tree")]
    [InlineData(1000,true,"min-cost",4,"exact-integer-branch-tree")]
    public void ExactObjectiveAndOriginalMetricConstraints(int max,bool mixed,string goal,int expected,string method)
    {
        var s=Read(Model(max,mixed));var r=StudySolver.Solve(s,goal);
        Assert.Equal("ProvenOptimal",r.Status);Assert.Equal(method,r.Method);
        Assert.Equal(Q.Of(expected),r.Result!.Objective);Assert.Equal(r.Result.Objective,r.Result.LowerBound);
        Assert.Equal(Q.Of(4),r.Result.MetricTotals!["emissions"]);
        Assert.Equal(r.Result.Objective,StudyVerifier.Verify(s,r.Evidence!).Objective);
        var p=r.Evidence!;
        Assert.Throws<StudyException>(()=>StudyVerifier.Verify(s,p with{Decisions=new(){{"activity|each",3}}}));
        if(p.Branches is {} tree)Assert.Throws<StudyException>(()=>StudyVerifier.Verify(s,p with{Branches=tree[..^1]}));
    }
    [Fact] public void NetCostSoftOrderAndIntegerOnlyInfeasibility()
    {
        var s=Read(Model(1000,true,true));var r=StudySolver.Solve(s,"min-net-cost");
        Assert.Equal("ProvenOptimal",r.Status);Assert.Equal("exact-integer-branch-tree",r.Method);
        Assert.Equal(Q.Of(-26),r.Result!.Objective);Assert.Equal(Q.Of(30),r.Result.Revenue);
        Assert.Equal(Q.Of(3),r.Result.Delivered!["order"]);
        foreach(string goal in new[]{"min-net-cost","min-metric:emissions"})
        {
            var no=Read(Model(100000,only:true));var v=StudySolver.Solve(no,goal);
            Assert.Equal("ProvenInfeasible",v.Status);
            Assert.Equal("exact-integer-branch-tree",v.Method);
            Assert.Equal(v.Status,StudyVerifier.Verify(no,v.Evidence!).Status);
        }
    }
    [Fact] public void FiniteEnumerationCannotIgnoreImpactCaps()
    {
        var d=Model(3);var p=d.Planning!;
        var no=Read(d with{Planning=p with{Metrics=[p.Metrics![0] with{Limit=3}]}});
        foreach(string goal in new[]{"min-cost","min-net-cost","min-metric:emissions"})
        {
            var r=StudySolver.Solve(no,goal);Assert.Equal("ProvenInfeasible",r.Status);
            Assert.Equal("finite-integer-enumeration",r.Method);Assert.Equal(r.Status,StudyVerifier.Verify(no,r.Evidence!).Status);
        }
    }
}
