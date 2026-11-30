using WowDi.IndustrialPlanning;
using WowDi.PreciseScheduling;
using Xunit;

namespace WowDi.Cli.Tests;
public sealed class PreciseScheduleTests
{
    private static ScheduleSource Fixture()=>new("wowdi.precise-scheduling/1","t","m","r",DateTimeOffset.UnixEpoch,6,1,"USD",
        [new("m1","A",[new(0,6)])],[new("w1",["skill"],[new(0,6)])],
        [new("m1","A","B",1,2),new("m1","B","A",1,2)],
        [new("A","A","skill",0,2,6,[new("m1",2,1,4,0)],[]),
         new("B","B","skill",0,5,6,[new("m1",2,1,1,0)],["A"])],["tardiness","cash","setupSeconds"]);
    private static AdmittedSchedule Admit(ScheduleSource m)=>AdmittedSchedule.Read(StudyWire.Encode(m));
    [Fact]
    public void ExactSecondsSetupPrecedenceAndIndependentProof()
    {
        var admitted=Admit(Fixture());var result=ScheduleSolver.Solve(admitted);
        Assert.Equal("ProvenOptimal",result.Status);Assert.Equal(new long[]{0,4,1},result.Verdict!.Objective);
        Assert.Equal(25,result.Verdict.CheckedAssignments);
        Assert.Equal(0,result.Evidence!.Placements.Single(p=>p.Job=="A").Start);
        Assert.Equal(3,result.Evidence.Placements.Single(p=>p.Job=="B").Start);
        var bad=result.Evidence with{Placements=[new("A","m1","w1",0),new("B","m1","w1",2)]};
        Assert.Throws<StudyException>(()=>ScheduleVerifier.Replay(admitted,bad));
        Assert.Throws<StudyException>(()=>ScheduleVerifier.Replay(admitted,result.Evidence with{Objective=[0,0,0]}));
        Assert.Throws<StudyException>(()=>ScheduleVerifier.Replay(Admit(Fixture() with{RevisionId="r2"}),result.Evidence));
        Assert.Throws<StudyException>(()=>ScheduleVerifier.Replay(admitted,result.Evidence with{Status="ProvenInfeasible",Placements=[],Objective=null}));
        // Modifying a returned object does not change the frozen admitted source.
        admitted.Source.Jobs[0]=admitted.Source.Jobs[0] with{Due=0};
        Assert.Equal(new long[]{0,4,1},ScheduleVerifier.Replay(admitted,result.Evidence).Objective);
    }
    [Fact]
    public void SkillsShiftsAndSetupDowntimeCanProveInfeasible()
    {
        var m=Fixture();
        foreach(var altered in new[]{
            m with{Workers=[new("w1",["other"],[new(0,6)])]},
            m with{Workers=[new("w1",["skill"],[new(0,2),new(3,6)])]},
            m with{Machines=[new("m1","A",[new(0,2),new(3,6)])],Jobs=[m.Jobs[0],m.Jobs[1] with{Deadline=5}]},
            m with{Setups=[]}})
        {
            // Shift gap can be worked around if setup begins at 3 and finishes at 6.
            var input=Admit(altered);var r=ScheduleSolver.Solve(input);
            Assert.Equal(r.Status,ScheduleVerifier.Replay(input,r.Evidence!).Status);
        }
        var impossible=Admit(m with{Workers=[new("w1",["skill"],[new(0,2)])]});
        Assert.Equal("ProvenInfeasible",ScheduleSolver.Solve(impossible).Status);
    }
    [Fact]
    public void LexicographicPriorityChangesMachineWithoutInventingWeights()
    {
        var m=Fixture() with{Jobs=[new("A","A","skill",0,6,6,[new("m1",2,1,9,2),new("m2",2,4,1,0)],[])],
            Machines=[new("m1","A",[new(0,6)]),new("m2","A",[new(0,6)])],Setups=[],Objectives=["cash","emissions","qualityLoss"]};
        var a=ScheduleSolver.Solve(Admit(m));
        Assert.Equal("m1",a.Evidence!.Placements.Single().Machine);Assert.Equal(new long[]{1,9,2},a.Verdict!.Objective);
        var b=ScheduleSolver.Solve(Admit(m with{Objectives=["emissions","cash","qualityLoss"]}));
        Assert.Equal("m2",b.Evidence!.Placements.Single().Machine);Assert.Equal(new long[]{1,4,0},b.Verdict!.Objective);
        var wrong=a.Evidence with{Placements=[new("A","m2","w1",0)],Objective=[4,1,0]};
        Assert.Throws<StudyException>(()=>ScheduleVerifier.Replay(Admit(m),wrong));
    }
    [Fact]
    public void RejectCycleUnknownMachineBadGridAndBudget()
    {
        var m=Fixture();
        Assert.Throws<StudyException>(()=>Admit(m with{Jobs=[m.Jobs[0] with{Predecessors=["B"]},m.Jobs[1]]}));
        Assert.Throws<StudyException>(()=>Admit(m with{TickSeconds=2,Jobs=[m.Jobs[0],m.Jobs[1]]}));
        Assert.Throws<StudyException>(()=>Admit(m with{Jobs=[m.Jobs[0] with{Alternatives=[new("missing",1)]}]}));
        Assert.Throws<NotSupportedException>(()=>Admit(m with{HorizonSeconds=86400,Jobs=[m.Jobs[0] with{Deadline=86400},m.Jobs[1] with{Deadline=86400}]}));
        using var c=new CancellationTokenSource();c.Cancel();
        Assert.Throws<OperationCanceledException>(()=>ScheduleSolver.Solve(Admit(m),c.Token));
    }
    [Fact]
    public void SeededSmallSchedulesReplayWithIndependentEnumeration()
    {
        var rng=new Random(9123);var m=Fixture();int feasible=0,impossible=0;
        for(int i=0;i<80;i++)
        {
            var model=m with{RevisionId="r"+i,Jobs=[m.Jobs[0] with{Alternatives=[new("m1",rng.Next(1,4),rng.Next(0,6))]},
                m.Jobs[1] with{Alternatives=[new("m1",rng.Next(1,4),rng.Next(0,6))]}]};
            var admitted=Admit(model);var result=ScheduleSolver.Solve(admitted);
            var replay=ScheduleVerifier.Replay(admitted,result.Evidence!);
            // Independent closed form oracle: A then one-second setup then B.
            int a=model.Jobs[0].Alternatives[0].Seconds,b=model.Jobs[1].Alternatives[0].Seconds;
            if(a+1+b>6){Assert.Equal("ProvenInfeasible",replay.Status);impossible++;}
            else{Assert.Equal("ProvenOptimal",replay.Status);Assert.Equal(new long[]{Math.Max(0,a-2)+Math.Max(0,a+1+b-5),model.Jobs.Sum(j=>j.Alternatives[0].Cost)+2,1},replay.Objective);feasible++;}
        }
        Assert.True(feasible>0&&impossible>0);
    }
    [Fact]
    public void PreventivePolicyCreatesMandatoryJobsAndCannotBeOmitted()
    {
        var m=Fixture() with{Jobs=[new("A","A","skill",0,2,6,[new("m1",2,1)],[])],Setups=[],
            MaintenancePolicies=[new("service","m1","A","skill",3,3,1,1,"approved service calendar",2)]};
        var admitted=Admit(m);var r=ScheduleSolver.Solve(admitted);
        Assert.Equal("ProvenOptimal",r.Status);
        Assert.Equal(new long[]{0,5,0},r.Verdict!.Objective);
        Assert.Equal(2,r.Evidence!.Placements.Count(x=>x.Job.StartsWith("maintenance:",StringComparison.Ordinal)));
        Assert.Throws<StudyException>(()=>ScheduleVerifier.Replay(admitted,r.Evidence with{Placements=[r.Evidence.Placements.Single(x=>x.Job=="A")]}));
        var revised=m with{MaintenancePolicies=[m.MaintenancePolicies![0] with{FirstDue=2}]};
        Assert.Throws<StudyException>(()=>ScheduleVerifier.Replay(Admit(revised),r.Evidence));
        Assert.Throws<StudyException>(()=>Admit(m with{MaintenancePolicies=[m.MaintenancePolicies[0] with{Source=""}]}));
        var unavailable=Admit(m with{Workers=[new("w1",["skill"],[new(0,5)])]});
        Assert.Equal("ProvenInfeasible",ScheduleSolver.Solve(unavailable).Status);
    }
    [Fact]
    public async Task ActualCliSolveAndReplayRejectsEditedSource()
    {
        var d=Directory.CreateTempSubdirectory();
        try
        {
            string source=Path.Combine(d.FullName,"source.json"),proof=Path.Combine(d.FullName,"proof.json");
            File.WriteAllBytes(source,StudyWire.Encode(Fixture()));
            async Task<int> Run(string cmd){using var o=new StringWriter();using var e=new StringWriter();return await CliApplication.RunAsync(["study",cmd,source,"--evidence",proof],o,e);}
            Assert.Equal(0,await Run("schedule-solve"));Assert.Equal(0,await Run("schedule-verify"));
            File.WriteAllBytes(source,StudyWire.Encode(Fixture() with{RevisionId="other"}));Assert.Equal(4,await Run("schedule-verify"));
        }
        finally{d.Delete(true);}
    }
}
