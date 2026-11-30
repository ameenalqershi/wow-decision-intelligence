using WowDi.IndustrialPlanning;
using WowDi.PreciseScheduling;
using Xunit;
namespace WowDi.Cli.Tests;
public sealed class IndustrialScheduleDecompositionTests
{
    static ScheduleSource Cells(int n,bool decompose=true)
    {
        var machines=Enumerable.Range(0,n).Select(i=>new Machine("M"+i,"A",[new(0,3)])).ToArray();
        var workers=Enumerable.Range(0,n).Select(i=>new Worker("W"+i,["S"+i],[new(0,3)])).ToArray();
        var jobs=Enumerable.Range(0,n).SelectMany(i=>new[]{
            new Job("a"+i,"A","S"+i,0,2,3,[new("M"+i,1,2)],[]),
            new Job("b"+i,"A","S"+i,0,2,3,[new("M"+i,1,3)],["a"+i])}).ToArray();
        return new("wowdi.precise-scheduling/1","demo","cells","r1",new DateTimeOffset(2026,12,1,0,0,0,TimeSpan.Zero),3,1,"USD",machines,workers,[],jobs,["tardiness","cash"],Decompose:decompose?true:null);
    }
    static AdmittedSchedule Read(ScheduleSource s)=>AdmittedSchedule.Read(StudyWire.Encode(s));
    [Fact] public void LargeIndependentCellsHaveExactAdditiveOptimum()
    {
        var model=Read(Cells(64));var r=ScheduleSolver.Solve(model);
        Assert.Equal("ProvenOptimal",r.Status);
        Assert.Equal(new long[]{0,320},r.Verdict!.Objective);
        Assert.Equal(r.Verdict.Objective,r.Verdict.Bound);
        Assert.Equal(64,r.Verdict.ComponentCount);
        Assert.Equal(576,r.Verdict.CheckedAssignments);
        Assert.Equal(128,r.Evidence!.Placements.Length);
        var p=r.Evidence;
        Assert.Throws<StudyException>(()=>ScheduleVerifier.Replay(model,p with{Placements=p.Placements[..^1]}));
        Assert.Throws<StudyException>(()=>ScheduleVerifier.Replay(model,p with{Objective=[0,319]}));
        Assert.Throws<StudyException>(()=>ScheduleVerifier.Replay(model,p with{Status="ProvenInfeasible",Placements=[],Objective=null}));
        Assert.Throws<StudyException>(()=>ScheduleVerifier.Replay(Read(Cells(63)),p));
    }
    [Fact] public void DecompositionMatchesMonolithicOnSmallModels()
    {
        var a=ScheduleSolver.Solve(Read(Cells(3,false)));
        var b=ScheduleSolver.Solve(Read(Cells(3)));
        Assert.Equal(a.Verdict!.Objective,b.Verdict!.Objective);
        Assert.Equal(729,a.Verdict.CheckedAssignments);Assert.Equal(27,b.Verdict.CheckedAssignments);
    }
    [Fact] public void PossibleResourceAndPrecedenceSharingJoinsComponents()
    {
        var s=Cells(2);
        var shared=s with{Workers=[s.Workers[0] with{Skills=["S0","S1"]},s.Workers[1]]};
        Assert.Single(ScheduleComponents.Partition(Read(shared).Source));
        var alternatives=s with{Jobs=s.Jobs.Select(j=>j.Id=="a0"?j with{Alternatives=[..j.Alternatives,new("M1",1)]}:j).ToArray()};
        Assert.Single(ScheduleComponents.Partition(Read(alternatives).Source));
        var precedes=s with{Jobs=s.Jobs.Select(j=>j.Id=="a1"?j with{Predecessors=["b0"]}:j).ToArray()};
        Assert.Single(ScheduleComponents.Partition(Read(precedes).Source));
        var tooBig=Cells(7);tooBig=tooBig with{Workers=[new("shared",tooBig.Jobs.Select(j=>j.Skill).Distinct().ToArray(),[new(0,3)])]};
        Assert.Throws<NotSupportedException>(()=>Read(tooBig));
    }
    [Fact] public void InfeasibleCellMakesEntireScheduleInfeasible()
    {
        var s=Cells(8);s=s with{Workers=s.Workers.Where(w=>w.Id!="W7").ToArray()};
        var r=ScheduleSolver.Solve(Read(s));
        Assert.Equal("ProvenInfeasible",r.Status);Assert.Equal(8,r.Verdict!.ComponentCount);
        Assert.Empty(r.Evidence!.Placements);
    }
    [Fact] public void AutomaticMaintenanceIsNotLostDuringProjection()
    {
        var s=Cells(2);s=s with{MaintenancePolicies=[new("p","M0","A","S0",3,3,1,1,"synthetic",4)]};
        var m=Read(s);var r=ScheduleSolver.Solve(m);
        Assert.Equal("ProvenOptimal",r.Status);Assert.Equal(new long[]{0,14},r.Verdict!.Objective);
        Assert.Contains(r.Evidence!.Placements,p=>p.Job=="maintenance:p:3");
    }
}
