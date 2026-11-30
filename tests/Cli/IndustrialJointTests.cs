using WowDi.IndustrialPlanning;
using WowDi.JointPlanning;
using WowDi.PreciseScheduling;
using WowDi.Research.Sparse;
using Xunit;
namespace WowDi.Cli.Tests;
public sealed class IndustrialJointTests
{
    private static JointSource Fixture()
    {
        var path=Path.Combine(IndustrialPlanningTests.Samples,"..","IndustrialJoint","factory.json");
        return StudyWire.Decode<JointSource>(File.ReadAllBytes(path));
    }
    private static JointModel Read(JointSource s)=>JointModel.Read(StudyWire.Encode(s));
    [Fact]
    public void JointOptimumRejectsCheaperUnexecutableDailyPlan()
    {
        var s=Fixture();var m=Read(s);
        var daily=StudySolver.Solve(IndustrialStudy.Read(StudyWire.Encode(s.Planning)));
        Assert.Equal(Q.Of(4),daily.Result!.Objective);
        var r=JointSolver.Solve(m,30);
        Assert.Equal("ProvenOptimal",r.Status);Assert.Equal(Q.Of(15),r.Verdict!.Objective);Assert.Equal(r.Verdict.Objective,r.Verdict.Bound);
        Assert.Equal(Q.Of(12),r.Verdict.PlanningCost);Assert.Equal(Q.Of(3),r.Verdict.SchedulingCost);
        Assert.Equal(4,r.Verdict.CheckedSubsets);Assert.Equal("ProvenInfeasible",r.Evidence!.Leaves[3].Schedule!.Status);
        Assert.Single(r.Verdict.Schedule!.Placements.Where(x=>x.Job.StartsWith("job-")));
        Assert.Equal(Q.One,r.Verdict.Plan!.Decisions["activity|outside"]);
        Assert.Equal(r.Verdict.Objective,JointVerifier.Replay(m,r.Evidence).Objective);
        var p=r.Evidence;
        Assert.Throws<StudyException>(()=>JointVerifier.Replay(m,p with{Leaves=p.Leaves[..3]}));
        Assert.Throws<StudyException>(()=>JointVerifier.Replay(m,p with{Leaves=[p.Leaves[0],p.Leaves[1],p.Leaves[1],p.Leaves[3]]}));
        Assert.Throws<StudyException>(()=>JointVerifier.Replay(m,p with{Leaves=[p.Leaves[0],p.Leaves[1] with{Schedule=null},p.Leaves[2],p.Leaves[3]]}));
        Assert.Throws<StudyException>(()=>JointVerifier.Replay(m,p with{Leaves=[p.Leaves[0],p.Leaves[1] with{Schedule=p.Leaves[2].Schedule},p.Leaves[2],p.Leaves[3]]}));
        Assert.Throws<StudyException>(()=>JointVerifier.Replay(Read(s with{ScheduleCashScale=2}),p));
    }
    [Fact]
    public void ExpandedMachineCalendarEnablesBothBatchesAndRecomputesOptimum()
    {
        var s=Fixture();var sc=s.Scheduling;
        sc=sc with{HorizonSeconds=5,Machines=[sc.Machines[0] with{Available=[new(0,5)]}],
            Workers=[sc.Workers[0] with{Available=[new(0,5)]}],
            Jobs=sc.Jobs.Select(j=>j.Kind=="maintenance"?j with{Release=4,Due=5,Deadline=5}:j with{Due=5,Deadline=5}).ToArray()};
        var r=JointSolver.Solve(Read(s with{Scheduling=sc}),30);
        Assert.Equal("ProvenOptimal",r.Status);Assert.Equal(Q.Of(9),r.Verdict!.Objective);Assert.Equal(3,r.Verdict.SelectedMask);
        Assert.Equal(Q.Of(4),r.Verdict.PlanningCost);Assert.Equal(Q.Of(5),r.Verdict.SchedulingCost);
    }
    [Fact]
    public void NoOutsourcingMeansProvenJointInfeasibilityDespiteDailyFeasibility()
    {
        var s=Fixture();var p=s.Planning.Planning!;
        s=s with{Planning=s.Planning with{Planning=p with{Activities=p.Activities.Where(a=>a.Id!="outside").ToArray()}}};
        var r=JointSolver.Solve(Read(s),30);Assert.Equal("ProvenInfeasible",r.Status);
        Assert.All(r.Evidence!.Leaves.Take(3),l=>Assert.Null(l.Schedule));
        Assert.Equal("ProvenInfeasible",r.Evidence.Leaves[3].Schedule!.Status);
        Assert.Equal("ProvenInfeasible",JointVerifier.Replay(Read(s),r.Evidence).Status);
    }
    [Fact]
    public void AdmissionRejectsUnmappedBatchesCrossStageAndForeignIdentity()
    {
        var s=Fixture();Assert.Throws<StudyException>(()=>Read(s with{Links=[s.Links[0]]}));
        Assert.Throws<StudyException>(()=>Read(s with{Scheduling=s.Scheduling with{TenantId="other"}}));
        var p=s.Planning.Planning!;
        var acts=p.Activities.Select(a=>a.Id=="batch-b"?a with{Flows=[new("part","ea",new DateOnly(2026,12,1),-1),new("finished","ea",new DateOnly(2026,12,1),1)]}:a).ToArray();
        Assert.Throws<StudyException>(()=>Read(s with{Planning=s.Planning with{Planning=p with{Activities=acts}}}));
        Assert.Throws<StudyException>(()=>Read(s with{Planning=s.Planning with{Planning=p with{Budgets=[new("B",["raw"],1)]}}}));
    }
    [Fact]
    public void CancellationNeverReturnsPartialCertificate()
    {
        using var ct=new CancellationTokenSource();ct.Cancel();
        Assert.Throws<OperationCanceledException>(()=>JointSolver.Solve(Read(Fixture()),30,ct.Token));
    }
}
