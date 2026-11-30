using WowDi.IndustrialPlanning;
using WowDi.JointPlanning;
using WowDi.Research.Sparse;
using Xunit;
namespace WowDi.Cli.Tests;
public sealed class IndustrialJointPolicyTests
{
    private static JointPolicySource Fixture()=>StudyWire.Decode<JointPolicySource>(File.ReadAllBytes(Path.Combine(IndustrialPlanningTests.Samples,"..","IndustrialJoint","policy.json")));
    private static JointPolicyModel Read(JointPolicySource s)=>JointPolicyModel.Read(StudyWire.Encode(s));
    [Theory]
    [InlineData("expected-cost")]
    [InlineData("worst-cost")]
    public void OneDecisionBeforeMachineAvailabilityIsKnown(string objective)
    {
        var s=Fixture() with{Objective=objective};var m=Read(s);
        var r=JointPolicySolver.Solve(m,30);
        Assert.Equal("ProvenOptimal",r.Status);var v=r.Verdict!;
        Assert.Equal(Q.Of(15),v.Objective);Assert.Equal(v.Objective,v.Bound);
        Assert.Equal(Q.Of(15),v.ExpectedCost);Assert.Equal(Q.Of(15),v.WorstCost);
        Assert.Equal(Q.Of(12),v.PerfectInformationCost);Assert.Equal(Q.Of(3),v.InformationValue);
        Assert.All(v.Recourse!,x=>Assert.Equal(v.SharedMask,x.Decision.SelectedMask));
        Assert.Equal(v.Objective,JointPolicyVerifier.Replay(m,r.Evidence!).Objective);
        var p=r.Evidence!;
        Assert.Throws<StudyException>(()=>JointPolicyVerifier.Replay(m,p with{Scenarios=[p.Scenarios[0]]}));
        Assert.Throws<StudyException>(()=>JointPolicyVerifier.Replay(m,p with{Scenarios=[p.Scenarios[1],p.Scenarios[0]]}));
        Assert.Throws<StudyException>(()=>JointPolicyVerifier.Replay(Read(s with{Scenarios=[s.Scenarios[0] with{Probability=Q.Of(1,4)},s.Scenarios[1] with{Probability=Q.Of(3,4)}]}),p));
    }
    [Fact]
    public void IndividualFeasibilityDoesNotImplyCommonFeasibility()
    {
        var s=Fixture();var a=s.Scenarios[0].Model;
        var p=a.Planning.Planning!;
        a=a with{Planning=a.Planning with{Orders=a.Planning.Orders.Select(o=>o with{Quantity=1}).ToArray(),
            Planning=p with{Activities=p.Activities.Where(x=>x.Id!="outside").ToArray()}},
            Scheduling=a.Scheduling with{Jobs=a.Scheduling.Jobs.Select(j=>j.Id=="job-a"?j with{Skill="a"}:j.Id=="job-b"?j with{Skill="b"}:j).ToArray(),
            Workers=[a.Scheduling.Workers[0] with{Skills=["a","service"]}]}};
        var b=a with{Planning=a.Planning with{RevisionId="b"},Scheduling=a.Scheduling with{RevisionId="b",Workers=[a.Scheduling.Workers[0] with{Skills=["b","service"]}]}};
        Assert.Equal("ProvenOptimal",JointSolver.Solve(JointModel.Read(StudyWire.Encode(a)),30).Status);
        Assert.Equal("ProvenOptimal",JointSolver.Solve(JointModel.Read(StudyWire.Encode(b)),30).Status);
        var m=Read(s with{Scenarios=[s.Scenarios[0] with{Model=a},s.Scenarios[1] with{Model=b}]});
        var r=JointPolicySolver.Solve(m,30);Assert.Equal("ProvenInfeasible",r.Status);
        Assert.Equal(Q.Of(5),r.Verdict!.PerfectInformationCost);Assert.Null(r.Verdict.SharedMask);
        Assert.Equal(r.Status,JointPolicyVerifier.Replay(m,r.Evidence!).Status);
    }
    [Fact]
    public void RejectInvalidProbabilitiesAndBatchSemanticChanges()
    {
        var s=Fixture();
        Assert.Throws<StudyException>(()=>Read(s with{Scenarios=[s.Scenarios[0] with{Probability=0},s.Scenarios[1] with{Probability=1}]}));
        var b=s.Scenarios[1].Model;var p=b.Planning.Planning!;
        b=b with{Planning=b.Planning with{Planning=p with{Activities=p.Activities.Select(a=>a.Id=="batch-a"?a with{Costs=new(){{"production",2}}}:a).ToArray()}}};
        Assert.Throws<StudyException>(()=>Read(s with{Scenarios=[s.Scenarios[0],s.Scenarios[1] with{Model=b}]}));
    }
}
