using WowDi.IndustrialPlanning;
using WowDi.Research.Sparse;
using Xunit;
namespace WowDi.Cli.Tests;
public sealed class IndustrialBranchTests
{
    private static readonly DateOnly D=new(2026,12,1);
    private static StudyData Model(int demand,int max=1000,bool mixed=true,bool only=false)
    {
        var pack=new Activity("pack","purchase",D,max,[new("item","ea",D,2)],Integer:true,Costs:new(){{"raw",1}});
        var each=new Activity("each","purchase",D,max,[new("item","ea",D,1)],Integer:!mixed,Costs:new(){{"raw",3}});
        return new("wowdi.industrial-planning/1","t","tree","r",[new("o","item","ea",D,demand)],"USD",new(only?[pack]:[pack,each]));
    }
    private static IndustrialStudy Read(StudyData d)=>IndustrialStudy.Read(StudyWire.Encode(d));
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BranchClosesIntegerGapWithoutEnumeratingMillionAssignments(bool mixed)
    {
        var input=Read(Model(3,mixed:mixed));var r=StudySolver.Solve(input);
        Assert.Equal("ProvenOptimal",r.Status);Assert.Equal("exact-integer-branch-tree",r.Method);
        Assert.Equal(Q.Of(4),r.Result!.Objective);Assert.Equal(Q.Of(4),r.Result.LowerBound);
        var p=r.Evidence!;Assert.NotNull(p.Branches);Assert.Equal(3,p.Branches!.Length);
        Assert.Equal(r.Status,StudyVerifier.Verify(input,p).Status);
        Assert.Throws<StudyException>(()=>StudyVerifier.Verify(input,p with{Branches=p.Branches[..^1]}));
        Assert.Throws<StudyException>(()=>StudyVerifier.Verify(input,p with{Branches=[..p.Branches,p.Branches[0]]}));
        Assert.Throws<StudyException>(()=>StudyVerifier.Verify(input,p with{Branches=[p.Branches[0] with{Cut=Q.Of(1000)},..p.Branches[1..]]}));
        Assert.Throws<StudyException>(()=>StudyVerifier.Verify(input,p with{Branches=[p.Branches[0] with{Activity="missing"},..p.Branches[1..]]}));
        Assert.Throws<StudyException>(()=>StudyVerifier.Verify(input,p with{Branches=p.Branches.Select(n=>n.Kind=="bound"?n with{Multipliers=[]}:n).ToArray()}));
        Assert.Throws<StudyException>(()=>StudyVerifier.Verify(input,p with{Witness="branch-infeasibility",Decisions=[]}));
        Assert.Throws<StudyException>(()=>StudyVerifier.Verify(Read(Model(5,mixed:mixed)),p));
    }
    [Fact]
    public void IntegerInfeasibilityUsesCompleteContradictionTree()
    {
        var input=Read(Model(3,max:100000,only:true));var r=StudySolver.Solve(input);
        Assert.Equal("ProvenInfeasible",r.Status);Assert.Equal("exact-integer-branch-tree",r.Method);
        Assert.Equal(3,r.Evidence!.Branches!.Length);
        Assert.All(r.Evidence.Branches.Skip(1),n=>Assert.Equal("infeasible",n.Kind));
        Assert.Throws<StudyException>(()=>StudyVerifier.Verify(input,r.Evidence with{Branches=[r.Evidence.Branches[0],r.Evidence.Branches[1] with{Multipliers=[]},r.Evidence.Branches[2]]}));
    }
    [Fact]
    public void OutsideTreeProfileRetainsCertifiedGap()
    {
        var d=Model(3);var extra=Enumerable.Range(0,255).Select(i=>new Activity("fixed"+i,"purchase",D,0,[new("item","ea",D,1)],Costs:[])).ToArray();
        var input=Read(d with{Planning=new([..d.Planning!.Activities,..extra])});
        var r=StudySolver.Solve(input);
        Assert.Equal("CertifiedGap",r.Status);
        Assert.Equal(Q.Of(4),r.Result!.Objective);Assert.Equal(Q.Of(3,2),r.Result.LowerBound);
        Assert.Null(r.Evidence!.Branches);
    }
    [Fact]
    public void MixedCostAgainstAnalyticalOracle()
    {
        for(int n=1;n<=21;n+=2)
        {
            var input=Read(Model(n));var r=StudySolver.Solve(input);
            Assert.Equal("ProvenOptimal",r.Status);Assert.Equal(Q.Of(n/2+3),r.Result!.Objective);
            Assert.Equal(r.Result.Objective,StudyVerifier.Verify(input,r.Evidence!).LowerBound);
        }
    }
}
