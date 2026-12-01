using WowDi.IndustrialPlanning;
using WowDi.Research.Sparse;
using Xunit;
namespace WowDi.Cli.Tests;
public sealed class IndustrialFiniteIntegerTests
{
    private static readonly DateOnly Day=new(2026,12,1);
    private static StudyData Fixture(int demand,int maximum=3)=>new("wowdi.industrial-planning/1","t","m","r",
        [new("o","part","ea",Day,demand)],"USD",new([
            new("pack","purchase",Day,maximum,[new("part","ea",Day,2)],Integer:true,Costs:new(){{"raw",1}}),
            new("each","purchase",Day,maximum,[new("part","ea",Day,1)],Integer:true,Costs:new(){{"raw",3}})]));
    private static IndustrialStudy Read(StudyData s)=>IndustrialStudy.Read(StudyWire.Encode(s));
    [Fact]
    public void ExactIntegerGapClosesAndIntegerOnlyInfeasibilityProven()
    {
        var input=Read(Fixture(3));var run=StudySolver.Solve(input);
        Assert.Equal("ProvenOptimal",run.Status);Assert.Equal("finite-integer-enumeration",run.Method);
        Assert.Equal(Q.Of(4),run.Result!.Objective);Assert.Equal(Q.Of(4),run.Result.LowerBound);Assert.Equal(16,run.Result.CheckedAssignments);
        var proof=run.Evidence!;
        Assert.Throws<StudyException>(()=>StudyVerifier.Verify(input,proof with{Decisions=new(){{"activity|each",3}}}));
        Assert.Throws<StudyException>(()=>StudyVerifier.Verify(Read(Fixture(4)),proof));
        Assert.Throws<StudyException>(()=>StudyVerifier.Verify(input,proof with{Witness="finite-infeasibility",Decisions=[]}));
        var only=Fixture(3);only=only with{Planning=new([only.Planning!.Activities[0]])};
        var odd=Read(only);var no=StudySolver.Solve(odd);
        Assert.Equal("ProvenInfeasible",no.Status);Assert.Equal(4,no.Result!.CheckedAssignments);Assert.Null(no.Result.ContradictionMargin);
        Assert.Equal("ProvenInfeasible",StudyVerifier.Verify(odd,no.Evidence!).Status);
    }
    [Fact]
    public void SeededIntegerCostsMatchIndependentClosedFormOracle()
    {
        for(int demand=0;demand<12;demand++)
        for(int max=1;max<=5;max++)
        {
            var s=Read(Fixture(demand,max));var r=StudySolver.Solve(s);
            int[] options=(from a in Enumerable.Range(0,max+1) from b in Enumerable.Range(0,max+1) where 2*a+b==demand select a+3*b).ToArray();
            if(options.Length==0)Assert.Equal("ProvenInfeasible",r.Status);
            else{Assert.Equal("ProvenOptimal",r.Status);Assert.Equal(Q.Of(options.Min()),r.Result!.Objective);}
            Assert.Equal(r.Status,StudyVerifier.Verify(s,r.Evidence!).Status);
        }
    }
    [Fact]
    public void MixedOrExcessiveDomainsCannotUseEnumerationProof()
    {
        var input=Read(Fixture(3));var r=StudySolver.Solve(input);var mixed=Fixture(3);
        mixed=mixed with{Planning=new([mixed.Planning!.Activities[0],mixed.Planning.Activities[1] with{Integer=false}])};
        var target=Read(mixed);
        var rebound=r.Evidence! with{SourceSha256=target.SourceSha256};
        Assert.Throws<StudyException>(()=>StudyVerifier.Verify(target,rebound));
        target=Read(Fixture(3,1000));Assert.Throws<StudyException>(()=>StudyVerifier.Verify(target,rebound with{SourceSha256=target.SourceSha256}));
    }
}
