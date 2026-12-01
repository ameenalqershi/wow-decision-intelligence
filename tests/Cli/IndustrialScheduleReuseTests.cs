using WowDi.IndustrialPlanning;
using WowDi.PreciseScheduling;
using Xunit;
namespace WowDi.Cli.Tests;
public sealed class IndustrialScheduleReuseTests
{
    static ScheduleSource Fixture()=>StudyWire.Decode<ScheduleSource>(File.ReadAllBytes(Path.Combine(IndustrialPlanningTests.Samples,"..","IndustrialScheduling","decomposition","small.json")));
    static AdmittedSchedule Read(ScheduleSource s)=>AdmittedSchedule.Read(StudyWire.Encode(s));
    [Fact] public void LocalChangeReusesOtherComponentsAndMatchesColdSolve()
    {
        var old=Fixture();var baseline=Read(old);var previous=ScheduleSolver.Solve(baseline);
        var changed=Read(old with{RevisionId="r2",Jobs=old.Jobs.Select(j=>j.Id=="b0"?j with{Alternatives=[j.Alternatives[0] with{Cost=8}]}:j).ToArray()});
        var r=ScheduleSolver.Reoptimize(baseline,previous.Evidence!,changed);
        Assert.Equal("ProvenOptimal",r.Status);Assert.Equal(2,r.ReusedComponents);Assert.Equal(1,r.SolvedComponents);
        Assert.Equal(new long[]{0,20},r.Verdict!.Objective);
        var cold=ScheduleSolver.Solve(changed);
        Assert.Equal(cold.Verdict!.Objective,r.Verdict.Objective);Assert.True(r.CandidateLeaves<cold.CandidateLeaves);
        Assert.Equal(27,r.BaselineCheckedAssignments);Assert.Equal(27,r.Verdict.CheckedAssignments);
        Assert.Equal(changed.Hash,r.Evidence!.SourceSha256);
        Assert.Throws<StudyException>(()=>ScheduleVerifier.Replay(changed,previous.Evidence!));
        Assert.Equal(r.Verdict.Objective,ScheduleVerifier.Replay(changed,r.Evidence).Objective);
    }
    [Fact] public void ResourceMergeInvalidatesBothOldComponents()
    {
        var old=Fixture();var baseline=Read(old);var p=ScheduleSolver.Solve(baseline).Evidence!;
        var next=Read(old with{RevisionId="r2",Workers=old.Workers.Select(w=>w.Id=="W0"?w with{Skills=["S0","S1"]}:w).ToArray()});
        var r=ScheduleSolver.Reoptimize(baseline,p,next);var cold=ScheduleSolver.Solve(next);
        Assert.Equal(1,r.ReusedComponents);Assert.Equal(1,r.SolvedComponents);Assert.Equal(2,r.Verdict!.ComponentCount);
        Assert.Equal(cold.Verdict!.Objective,r.Verdict.Objective);
    }
    [Fact] public void ObjectiveAndCalendarChangesInvalidateCache()
    {
        var old=Fixture();var baseline=Read(old);var p=ScheduleSolver.Solve(baseline).Evidence!;
        var changed=Read(old with{RevisionId="r2",Objectives=["cash","tardiness"]});
        var r=ScheduleSolver.Reoptimize(baseline,p,changed);
        Assert.Equal(0,r.ReusedComponents);Assert.Equal(3,r.SolvedComponents);Assert.Equal(new long[]{15,0},r.Verdict!.Objective);
        var no=Read(old with{RevisionId="r3",Workers=old.Workers.Select(w=>w.Id=="W2"?w with{Available=[new(0,1)]}:w).ToArray()});
        Assert.Equal("ProvenInfeasible",ScheduleSolver.Reoptimize(baseline,p,no).Status);
    }
    [Fact] public void InvalidBaselineOrCrossTenantCannotBeReused()
    {
        var old=Fixture();var baseline=Read(old);var p=ScheduleSolver.Solve(baseline).Evidence!;
        var next=Read(old with{RevisionId="r2"});
        Assert.Throws<StudyException>(()=>ScheduleSolver.Reoptimize(baseline,p with{Objective=[0,1]},next));
        Assert.Throws<StudyException>(()=>ScheduleSolver.Reoptimize(baseline,p,Read(old with{RevisionId="r2",TenantId="other"})));
        Assert.Throws<StudyException>(()=>ScheduleSolver.Reoptimize(baseline,p,baseline));
        using var c=new CancellationTokenSource();c.Cancel();
        Assert.Throws<OperationCanceledException>(()=>ScheduleSolver.Reoptimize(baseline,p,next,c.Token));
    }
}
