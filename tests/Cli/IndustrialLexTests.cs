using WowDi.IndustrialPlanning;
using WowDi.Research.Sparse;
using Xunit;
namespace WowDi.Cli.Tests;
public sealed class IndustrialLexTests
{
    static LexSource Fixture(params string[] goals)=>new("wowdi.industrial-lex/1",
        StudyWire.Decode<StudyData>(File.ReadAllBytes(Path.Combine(IndustrialPlanningTests.Samples,"impact","factory.json"))),goals);
    static LexModel Read(LexSource s)=>LexModel.Read(StudyWire.Encode(s));
    [Theory]
    [InlineData("min-cost","min-metric:emissions",38,26)]
    [InlineData("min-metric:emissions","min-cost",10,50)]
    [InlineData("min-net-cost","min-metric:emissions",-42,26)]
    public void PriorityOrderPreservesEarlierOptima(string a,string b,int x,int y)
    {
        var m=Read(Fixture(a,b));var r=LexSolver.Solve(m);
        Assert.Equal("ProvenOptimal",r.Status);Assert.Equal(new Q[]{x,y},r.Verdict!.Objectives.Select(o=>o.Value));
        Assert.Equal(r.Verdict.Objectives,LexVerifier.Replay(m,r.Evidence!).Objectives);
        var p=r.Evidence!;
        Assert.Throws<StudyException>(()=>LexVerifier.Replay(m,p with{Stages=[p.Stages[0]]}));
        Assert.Throws<StudyException>(()=>LexVerifier.Replay(m,p with{Stages=p.Stages.Reverse().ToArray()}));
        Assert.Throws<StudyException>(()=>LexVerifier.Replay(Read(Fixture(b,a)),p));
        var unbound=StudySolver.Solve(IndustrialStudy.Read(StudyWire.Encode(m.Source.Model)),b);
        Assert.Throws<StudyException>(()=>LexVerifier.Replay(m,p with{Stages=[p.Stages[0],unbound.Evidence!]}));
    }
    [Fact]
    public void ThreePrioritiesAndOriginalInfeasibility()
    {
        var s=Fixture("min-metric:quality-loss","min-cost","min-metric:emissions");var r=LexSolver.Solve(Read(s));
        Assert.Equal("ProvenOptimal",r.Status);Assert.Equal(new Q[]{0,50,10},r.Verdict!.Objectives.Select(o=>o.Value));
        var p=s.Model.Planning!;
        var no=s with{Model=s.Model with{Planning=p with{Metrics=p.Metrics!.Select(m=>m.Id=="emissions"?m with{Limit=9}:m).ToArray()}}};
        var n=LexSolver.Solve(Read(no));Assert.Equal("ProvenInfeasible",n.Status);Assert.Single(n.Evidence!.Stages);
    }
    [Fact]
    public void FixedRevenueRequirementAndShortageCostLock()
    {
        var s=Fixture("min-net-cost","min-metric:emissions");var order=s.Model.Orders[0] with{MinimumDelivery=0,ShortfallPenalty=1};
        s=s with{Model=s.Model with{Orders=[order]}};
        Assert.Throws<NotSupportedException>(()=>Read(s));
        var r=LexSolver.Solve(Read(s with{Objectives=["min-cost","min-metric:emissions","min-net-cost"]}));
        Assert.Equal("ProvenOptimal",r.Status);Assert.Equal(new Q[]{10,0,10},r.Verdict!.Objectives.Select(o=>o.Value));
    }
    [Fact]
    public void RejectUnknownDuplicateAndCancellation()
    {
        Assert.Throws<StudyException>(()=>Read(Fixture("min-cost","min-cost")));
        Assert.Throws<StudyException>(()=>Read(Fixture("min-cost","min-metric:missing")));
        using var c=new CancellationTokenSource();c.Cancel();
        Assert.Throws<OperationCanceledException>(()=>LexSolver.Solve(Read(Fixture("min-cost","min-metric:emissions")),30,c.Token));
    }
}
