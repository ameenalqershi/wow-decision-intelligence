using WowDi.IndustrialPlanning;
using WowDi.JointPlanning;
using WowDi.PreciseScheduling;
using WowDi.Research.Sparse;
using Xunit;
namespace WowDi.Cli.Tests;
public sealed class IndustrialJointConditionTests
{
    static JointSource Fixture(int horizon=4,int threshold=14)
    {
        var s=StudyWire.Decode<JointSource>(File.ReadAllBytes(Path.Combine(IndustrialPlanningTests.Samples,"..","IndustrialJoint","factory.json")));
        var sc=s.Scheduling;
        return s with{Scheduling=sc with{HorizonSeconds=horizon,Jobs=sc.Jobs.Where(j=>j.Kind!="maintenance").Select(j=>j with{Due=horizon,Deadline=horizon}).ToArray(),
            Machines=[sc.Machines[0] with{Available=[new(0,horizon)]}],Workers=[sc.Workers[0] with{Available=[new(0,horizon)]}],
            ConditionPolicies=[new("wear","machine","A","service","wear","index",threshold,[new(-2,8),new(-1,9),new(0,10)],0,1,horizon,1,1,"synthetic readings","synthetic policy",1)]}};
    }
    static JointModel Read(JointSource s)=>JointModel.Read(StudyWire.Encode(s));
    [Fact] public void ConditionObligationSurvivesAllBatchSubsets()
    {
        var m=Read(Fixture());var r=JointSolver.Solve(m,30);
        Assert.Equal("ProvenOptimal",r.Status);Assert.Equal(Q.Of(15),r.Verdict!.Objective);
        Assert.Equal(4,Assert.Single(r.Verdict.ConditionForecasts!).MaintenanceDeadlineSeconds);
        for(int i=0;i<m.Count;i++)Assert.Contains(m.Subproblem(i).Schedule.Source.Jobs,j=>j.Id=="condition:wear");
        Assert.Equal("ProvenInfeasible",r.Evidence!.Leaves[3].Schedule!.Status);
        var p=r.Evidence;var leaf=p.Leaves[r.Verdict.SelectedMask!.Value];
        var altered=leaf.Schedule! with{Placements=leaf.Schedule!.Placements.Where(x=>x.Job!="condition:wear").ToArray()};
        Assert.Throws<StudyException>(()=>JointVerifier.Replay(m,p with{Leaves=p.Leaves.Select(x=>x.Mask==leaf.Mask?x with{Schedule=altered}:x).ToArray()}));
        Assert.Throws<StudyException>(()=>JointVerifier.Replay(Read(Fixture(5,15)),p));
    }
    [Fact] public void MoreTimeAllowsBothBatchesAndOverduePreventsAll()
    {
        var r=JointSolver.Solve(Read(Fixture(5,15)),30);Assert.Equal(Q.Of(9),r.Verdict!.Objective);Assert.Equal(3,r.Verdict.SelectedMask);
        var m=Read(Fixture(4,10));var no=JointSolver.Solve(m,30);Assert.Equal("ProvenInfeasible",no.Status);
        Assert.All(no.Evidence!.Leaves,x=>Assert.Equal("ProvenInfeasible",x.Schedule!.Status));
    }
    [Fact] public void CalendarMaintenanceAlsoSurvivesSubsetAndSetupFamily()
    {
        var s=Fixture();var sc=s.Scheduling;
        sc=sc with{ConditionPolicies=null,MaintenancePolicies=[new("periodic","machine","B","service",4,4,1,2,"synthetic",1)],
            Setups=[new("machine","A","B",1)]};
        var m=Read(s with{Scheduling=sc});var r=JointSolver.Solve(m,30);
        Assert.Equal("ProvenOptimal",r.Status);Assert.Equal(Q.Of(15),r.Verdict!.Objective);
        Assert.Contains(m.Subproblem(0).Schedule.Source.Jobs,j=>j.Family=="B");
        Assert.Contains(m.Subproblem(0).Schedule.Source.Setups,j=>j.To=="B");
    }
}
