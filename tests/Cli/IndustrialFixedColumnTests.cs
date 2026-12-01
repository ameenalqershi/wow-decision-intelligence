using WowDi.IndustrialPlanning;
using WowDi.Research.Sparse;
using Xunit;
namespace WowDi.Cli.Tests;

public sealed class IndustrialFixedColumnTests
{
    static readonly DateOnly D=new(2026,12,1);
    static IndustrialStudy Read(StudyData d)=>IndustrialStudy.Read(StudyWire.Encode(d));
    static StudyData Mixed()
    {
        var a=new Activity("fixed","purchase",D,2,[new("part","ea",D,1)],Minimum:2,Costs:new(){{"raw",2}},Uses:[new("line","hour",D,Q.Of(1,2))]);
        var b=new Activity("pack","purchase",D,1000,[new("part","ea",D,2)],Integer:true,Costs:new(){{"raw",1}});
        var c=new Activity("each","purchase",D,1000,[new("part","ea",D,1)],Costs:new(){{"raw",3}});
        return new("wowdi.industrial-planning/1","demo","fixed","r1",[new("order","part","ea",D,5,RevenuePerUnit:10)],"USD",
            new([a,b,c],[new("line","hour",D,1)],[new("budget",["raw"],8)],Metrics:[new("impact","kg","test",new(){{"fixed",2},{"pack",1},{"each",3}},8)]));
    }
    [Theory]
    [InlineData("min-cost",8)]
    [InlineData("min-net-cost",-42)]
    [InlineData("min-metric:impact",8)]
    public void FixedSubstitutionLiftsMixedPrimalAndDual(string goal,int expected)
    {
        var s=Read(Mixed());var r=StudySolver.Solve(s,goal);
        Assert.Equal("ProvenOptimal",r.Status);Assert.Equal(Q.Of(expected),r.Result!.Objective);Assert.Equal(r.Result.Objective,r.Result.LowerBound);
        Assert.Equal(3,r.Reduction!.OriginalVariables);Assert.Equal(2,r.Reduction.ReducedVariables);
        Assert.Equal(Q.Of(2),r.Evidence!.Decisions["activity|fixed"]);
        Assert.Equal(Q.Of(8),r.Result.CashSpend);Assert.Equal(Q.Of(8),r.Result.MetricTotals!["impact"]);
        Assert.Equal(Q.One,r.Result.ResourceUse!["resource|line|2026-12-01"]);
        Assert.Equal(r.Result.Objective,StudyVerifier.Verify(s,r.Evidence).Objective);
        var decisions=new Dictionary<string,Q>(r.Evidence.Decisions);decisions.Remove("activity|fixed");
        Assert.Throws<StudyException>(()=>StudyVerifier.Verify(s,r.Evidence with{Decisions=decisions}));
    }
    [Fact] public void AllFixedAndContradictoryRowsAreHandledExactly()
    {
        var d=Mixed();var a=d.Planning!.Activities[0];
        d=d with{Orders=[d.Orders[0] with{Quantity=2}],Planning=new([a],[new("line","hour",D,1)])};
        var s=Read(d);var r=StudySolver.Solve(s,"min-net-cost");
        Assert.Equal("fixed-columns",r.Method);Assert.Equal("ProvenOptimal",r.Status);Assert.Equal(Q.Of(-16),r.Result!.Objective);
        Assert.Equal(0,r.Reduction!.ReducedVariables);
        foreach(var invalid in new[]{d with{Orders=[d.Orders[0] with{Quantity=3}]},d with{Planning=d.Planning! with{Capacities=[new("line","hour",D,0)]}}})
        {
            var no=Read(invalid);var q=StudySolver.Solve(no,"min-net-cost");
            Assert.Equal("ProvenInfeasible",q.Status);Assert.Equal("fixed-columns",q.Method);
            Assert.Equal(q.Status,StudyVerifier.Verify(no,q.Evidence!).Status);
        }
    }
    [Fact] public void LargeFixedMatrixReconstructsAllOriginalDecisions()
    {
        const int n=2000;
        var orders=Enumerable.Range(0,n+1).Select(i=>new Order("o"+i,"p"+i,"ea",D,1)).ToArray();
        var activities=orders.Select((o,i)=>new Activity("a"+i,"purchase",D,1,[new(o.Item,"ea",D,1)],Minimum:i<n?1:0,Costs:new(){{"raw",1}})).ToArray();
        var s=Read(new("wowdi.industrial-planning/1","demo","scale-fixed","r1",orders,"USD",new(activities)));
        var r=StudySolver.Solve(s);Assert.Equal("ProvenOptimal",r.Status);
        Assert.Equal(Q.Of(n+1),r.Result!.Objective);Assert.Equal(n+1,r.Evidence!.Decisions.Count);
        Assert.Equal(new StudyReduction(n+1,1,n+1,1),r.Reduction);
        Assert.Equal(r.Result.Objective,StudyVerifier.Verify(s,r.Evidence).Objective);
    }
}
