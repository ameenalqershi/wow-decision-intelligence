using WowDi.IndustrialPlanning;
using WowDi.Research.Sparse;
using Xunit;
namespace WowDi.Cli.Tests;

public sealed class IndustrialAutoDiscoveryTests
{
    static readonly DateOnly D=new(2026,12,1);
    static StudyData Fixture(int n=24,int factor=100000)
    {
        var orders=Enumerable.Range(0,n).Select(i=>new Order("o"+i,"part"+i,"ea",D,1)).ToArray();
        var acts=orders.SelectMany((o,i)=>new[]{
            new Activity("fast"+i,"purchase",D,1,[new(o.Item,"ea",D,1)],Integer:true,Uses:[new("r","slot",D,factor)],Costs:new(){{"raw",1}}),
            new Activity("slow"+i,"purchase",D,1,[new(o.Item,"ea",D,1)],Integer:true,Costs:new(){{"raw",5}})}).ToArray();
        return new("wowdi.industrial-planning/1","demo","auto","r1",orders,"USD",new(acts,[new("r","slot",D,factor*12+factor-1)]));
    }
    static IndustrialStudy Read(StudyData d)=>IndustrialStudy.Read(StudyWire.Encode(d));
    [Fact] public void DiscoverUnflaggedScaledModelAndBindProofToOriginal()
    {
        var d=Fixture();var s=Read(d);var r=StudySolver.Solve(s);
        Assert.Equal("exact-linked-capacity-dp",r.Method);Assert.Equal("ProvenOptimal",r.Status);
        Assert.Equal(Q.Of(72),r.Result!.Objective);Assert.Equal(r.Result.Objective,r.Result.LowerBound);
        Assert.Equal(s.SourceSha256,r.Evidence!.SourceSha256);Assert.Equal(r.Result.Objective,StudyVerifier.Verify(s,r.Evidence).Objective);
        var off=Read(d with{Planning=d.Planning! with{LinkedCapacityProof=false}});
        Assert.Throws<StudyException>(()=>StudyVerifier.Verify(off,r.Evidence with{SourceSha256=off.SourceSha256}));
        Assert.NotEqual("exact-linked-capacity-dp",StudySolver.Solve(off).Method);
    }
    [Fact] public void UnsupportedConstraintsRetainGenericPath()
    {
        var d=Fixture(24,1);var p=d.Planning!;
        foreach(var v in new[]{d with{Planning=p with{Budgets=[new("budget",["raw"],120)]}},
            d with{Planning=p with{Metrics=[new("impact","kg","test",p.Activities.ToDictionary(a=>a.Id,_=>Q.One),24)]}},
            d with{Planning=p with{Activities=p.Activities.Select(a=>a with{Integer=false}).ToArray()}},
            d with{Orders=[d.Orders[0] with{MinimumDelivery=0,ShortfallPenalty=1},..d.Orders[1..]]}})
        {
            var run=StudySolver.Solve(Read(v));
            Assert.NotEqual("exact-linked-capacity-dp",run.Method);
            Assert.Equal("ProvenOptimal",run.Status);
        }
    }
    [Fact] public void BudgetGuardDoesNotRejectOrdinaryModel()
    {
        var d=Fixture(24,1);var p=d.Planning!;
        var next=d with{Planning=p with{Capacities=[new("r","slot",D,1000000001)]}};
        var r=StudySolver.Solve(Read(next));Assert.NotEqual("exact-linked-capacity-dp",r.Method);
        Assert.Equal("ProvenOptimal",r.Status);Assert.Equal(Q.Of(24),r.Result!.Objective);
    }
}
