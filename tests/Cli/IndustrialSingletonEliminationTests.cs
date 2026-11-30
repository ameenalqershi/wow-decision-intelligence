using WowDi.IndustrialPlanning;
using WowDi.Research.Sparse;
using Xunit;
namespace WowDi.Cli.Tests;
public sealed class IndustrialSingletonEliminationTests
{
    static readonly DateOnly D=new(2026,12,1);
    static IndustrialStudy Read(StudyData d)=>IndustrialStudy.Read(StudyWire.Encode(d));
    static StudyData Chain(int cap=8,bool integer=false)
    {
        var buy=new Activity("buy","purchase",D,10,[new("raw","kg",D,2)],Integer:integer,Uses:[new("line","h",D,1)],Costs:new(){{"raw",2}});
        var make=new Activity("make","production",D,10,[new("raw","kg",D,-3),new("finished","ea",D,2)],Uses:[new("line","h",D,1)],Costs:new(){{"process",1}});
        return new("wowdi.industrial-planning/1","demo","singleton","r1",
            [new("o","finished","ea",D,6,RevenuePerUnit:10)],"USD",
            new([buy,make],[new("line","h",D,cap)],Metrics:[new("impact","kg","synthetic",new(){{"buy",2},{"make",1}},20)]));
    }
    [Theory]
    [InlineData("min-cost",12)]
    [InlineData("min-net-cost",-48)]
    [InlineData("min-metric:impact",12)]
    public void ChainInfersFractionalValuesAndLiftsDual(string goal,int expected)
    {
        var s=Read(Chain());var r=StudySolver.Solve(s,goal);
        Assert.Equal("ProvenOptimal",r.Status);Assert.Equal("singleton-equality",r.Method);
        Assert.Equal(Q.Of(expected),r.Result!.Objective);Assert.Equal(r.Result.Objective,r.Result.LowerBound);
        Assert.Equal(Q.Of(9,2),r.Evidence!.Decisions["activity|buy"]);Assert.Equal(Q.Of(3),r.Evidence.Decisions["activity|make"]);
        Assert.Equal(new StudyReduction(2,0,7,0),r.Reduction);
        Assert.Equal(r.Result.Objective,StudyVerifier.Verify(s,r.Evidence).Objective);
        var bad=new Dictionary<string,Q>(r.Evidence.Decisions);bad.Remove("activity|buy");
        Assert.Throws<StudyException>(()=>StudyVerifier.Verify(s,r.Evidence with{Decisions=bad}));
    }
    [Fact] public void CapacityContradictionAndNonintegralIntegerAreNotIgnored()
    {
        var s=Read(Chain(7));var r=StudySolver.Solve(s,"min-net-cost");
        Assert.Equal("ProvenInfeasible",r.Status);Assert.Equal("singleton-equality",r.Method);
        Assert.Equal(Q.Of(1,2),r.Result!.ContradictionMargin);
        Assert.Equal(r.Status,StudyVerifier.Verify(s,r.Evidence!).Status);
        var integer=Read(Chain(8,true));var q=StudySolver.Solve(integer);
        Assert.Equal("ProvenInfeasible",q.Status);Assert.Equal(q.Status,StudyVerifier.Verify(integer,q.Evidence!).Status);
    }
    [Fact] public void RemainingMixedBranchUsesOriginalRowMultipliers()
    {
        var d=Chain();var p=d.Planning!;
        var pack=new Activity("pack","purchase",D,1000,[new("other","ea",D,2)],Integer:true,Costs:new(){{"raw",1}});
        var each=new Activity("each","purchase",D,1000,[new("other","ea",D,1)],Costs:new(){{"raw",3}});
        d=d with{Orders=[..d.Orders,new("other","other","ea",D,3,RevenuePerUnit:10)],Planning=p with{Activities=[..p.Activities,pack,each],Metrics=null}};
        var s=Read(d);var r=StudySolver.Solve(s,"min-net-cost");
        Assert.Equal("ProvenOptimal",r.Status);Assert.Equal("exact-integer-branch-tree",r.Method);
        Assert.Equal(Q.Of(-74),r.Result!.Objective);Assert.Equal(r.Result.Objective,r.Result.LowerBound);
        Assert.Equal(2,r.Reduction!.ReducedVariables);
        Assert.Equal(r.Result.Objective,StudyVerifier.Verify(s,r.Evidence!).Objective);
    }
}
