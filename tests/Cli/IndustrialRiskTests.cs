using WowDi.IndustrialPlanning;
using WowDi.Research.Sparse;
using Xunit;
namespace WowDi.Cli.Tests;
public sealed class IndustrialRiskTests
{
    private static IndustrialStudy Baseline()=>IndustrialStudy.Read(StudyWire.ReadFile(Path.Combine(IndustrialPlanningTests.Samples,"factory.json")));
    private static WeightedScenario Scenario(IndustrialStudy b,string name,Q p)
    {
        var patch=StudyWire.Decode<ScenarioPatch>(StudyWire.ReadFile(Path.Combine(IndustrialPlanningTests.Samples,"scenarios",name+".json")));
        var revision=IndustrialStudy.Read(StudyScenarios.Apply(b,patch));var run=StudySolver.Solve(revision);
        return new(p,patch,run.Evidence!);
    }
    [Fact]
    public void ExactWeightedExpectedWorstAndTailCosts()
    {
        var b=Baseline();var a=Scenario(b,"new-line",Q.Of(3,4));var c=Scenario(b,"machine-down",Q.Of(1,4));
        var risk=new RiskManifest("wowdi.industrial-risk/1",b.SourceSha256,Q.Of(3,4),[a,c]);
        var result=ScenarioRisk.Assess(b,risk);
        Assert.Equal("AssessedPerfectRecourse",result.Status);
        Assert.Equal(Q.Of(32923,40),result.ExpectedCost!.Lower);Assert.Equal(result.ExpectedCost.Lower,result.ExpectedCost.Upper);
        Assert.Equal(Q.Of(10723,10),result.WorstCost!.Upper);
        Assert.Equal(result.WorstCost,result.ConditionalTailCost);
        Assert.Throws<StudyException>(()=>ScenarioRisk.Assess(b,risk with{Scenarios=[a,c with{Probability=Q.Of(1,2)}]}));
        Assert.Throws<StudyException>(()=>ScenarioRisk.Assess(b,risk with{Scenarios=[a,c with{Evidence=a.Evidence}]}));
    }
    [Fact]
    public void InfeasibleMassIsNotSilentlyExcludedOrPriced()
    {
        var b=Baseline();var a=Scenario(b,"new-line",Q.Of(9,10));var c=Scenario(b,"combined-outage",Q.Of(1,10));
        var r=ScenarioRisk.Assess(b,new("wowdi.industrial-risk/1",b.SourceSha256,Q.Of(9,10),[a,c]));
        Assert.Equal("InfeasibleScenarios",r.Status);Assert.Equal(Q.Of(1,10),r.InfeasibleProbability);
        Assert.Null(r.ExpectedCost);Assert.Null(r.WorstCost);Assert.Null(r.ConditionalTailCost);
    }
}
