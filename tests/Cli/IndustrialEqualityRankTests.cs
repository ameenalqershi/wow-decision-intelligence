using WowDi.IndustrialPlanning;
using WowDi.Research.Sparse;
using Xunit;
namespace WowDi.Cli.Tests;

public sealed class IndustrialEqualityRankTests
{
    static readonly DateOnly D=new(2026,12,1);
    static IndustrialStudy Read(StudyData d)=>IndustrialStudy.Read(StudyWire.Encode(d));
    static StudyData Fixture(int third=7)
    {
        var a=new Activity("a","production",D,10,[new("p","ea",D,1),new("q","ea",D,1),new("r","ea",D,2)],Costs:new(){{"process",1}});
        var b=new Activity("b","production",D,10,[new("p","ea",D,1),new("q","ea",D,2),new("r","ea",D,3)],Costs:new(){{"process",3}});
        return new("wowdi.industrial-planning/1","demo","rank","r1",[new("p","p","ea",D,3),new("q","q","ea",D,4),new("r","r","ea",D,third)],"USD",new([a,b]));
    }
    [Fact] public void NonProportionalLinearDependencyIsRemoved()
    {
        var s=Read(Fixture());var r=StudySolver.Solve(s);
        Assert.Equal("ProvenOptimal",r.Status);Assert.Equal(Q.Of(5),r.Result!.Objective);
        Assert.Equal(new StudyReduction(2,2,6,4,2,1),r.Reduction);
        Assert.Equal(Q.Of(2),r.Evidence!.Decisions["activity|a"]);Assert.Equal(Q.One,r.Evidence.Decisions["activity|b"]);
        Assert.Equal(r.Result.Objective,StudyVerifier.Verify(s,r.Evidence).LowerBound);
    }
    [Fact] public void InconsistentDependentEqualityHasExactSourceContradiction()
    {
        var s=Read(Fixture(8));var r=StudySolver.Solve(s);
        Assert.Equal("ProvenInfeasible",r.Status);Assert.Equal("equality-rank-contradiction",r.Method);
        Assert.Equal(Q.One,r.Result!.ContradictionMargin);
        Assert.Equal(3,r.Evidence!.Multipliers.Count);
        Assert.Equal(r.Status,StudyVerifier.Verify(s,r.Evidence).Status);
        Assert.Throws<StudyException>(()=>StudyVerifier.Verify(s,r.Evidence with{Multipliers=[]}));
    }
    [Fact] public void BranchProofRetainsOriginalDependentRows()
    {
        var pack=new Activity("pack","production",D,1000,[new("p","ea",D,2),new("q","ea",D,4)],Integer:true,Costs:new(){{"process",1}});
        var each=new Activity("each","production",D,1000,[new("p","ea",D,1),new("q","ea",D,2)],Costs:new(){{"process",3}});
        var s=Read(new("wowdi.industrial-planning/1","demo","rank","branch",[new("p","p","ea",D,3),new("q","q","ea",D,6)],"USD",new([pack,each])));
        var r=StudySolver.Solve(s);
        Assert.Equal("ProvenOptimal",r.Status);Assert.Equal("exact-integer-branch-tree",r.Method);
        Assert.Equal(Q.Of(4),r.Result!.Objective);Assert.Equal(new StudyReduction(2,2,4,2,1,1),r.Reduction);
        Assert.Equal(r.Result.Objective,StudyVerifier.Verify(s,r.Evidence!).LowerBound);
    }
}
