using WowDi.IndustrialPlanning;
using WowDi.PreciseScheduling;
using WowDi.Research.Sparse;
using Xunit;
namespace WowDi.Cli.Tests;
public sealed class IndustrialConditionMaintenanceTests
{
    static ConditionPolicy Policy()=>new("vibration","m","A","service","vibration","mm/s",20,
        [new(-4,10),new(-2,12),new(0,14)],0,2,12,2,2,"synthetic historian","synthetic engineering threshold",2);
    static ScheduleSource Model(ConditionPolicy p)=>new("wowdi.precise-scheduling/1","demo","condition","r1",DateTimeOffset.UnixEpoch,
        12,1,"USD",[new("m","A",[new(0,12)])],[new("w",["press","service"],[new(0,12)])],[],
        [new("production","A","press",0,3,12,[new("m",3,5)],[])],["tardiness","cash"],ConditionPolicies:[p]);
    static AdmittedSchedule Read(ScheduleSource s)=>AdmittedSchedule.Read(StudyWire.Encode(s));
    [Fact]
    public void ExactTrendObligationAndTampering()
    {
        var model=Model(Policy());var a=Read(model);var r=ScheduleSolver.Solve(a);
        Assert.Equal("ProvenOptimal",r.Status);Assert.Equal(new long[]{0,7},r.Verdict!.Objective);
        var f=Assert.Single(r.Verdict.ConditionForecasts!);
        Assert.Equal(Q.Of(1),f.RatePerSecond);Assert.Equal(Q.Of(6),f.ThresholdOffsetSeconds);Assert.Equal(6,f.MaintenanceDeadlineSeconds);
        Assert.Equal(4,r.Evidence!.Placements.Single(p=>p.Job=="condition:vibration").Start);
        Assert.Throws<StudyException>(()=>ScheduleVerifier.Replay(a,r.Evidence with{Placements=r.Evidence.Placements.Where(p=>p.Job!="condition:vibration").ToArray()}));
        var changed=model with{ConditionPolicies=[Policy() with{Threshold=21}]};
        Assert.Throws<StudyException>(()=>ScheduleVerifier.Replay(Read(changed),r.Evidence));
        Assert.Equal(r.Verdict.Objective,ScheduleVerifier.Replay(a,r.Evidence).Objective);
    }
    [Fact]
    public void FractionalCrossingRoundsDownAndOverdueIsInfeasible()
    {
        var p=Policy() with{Threshold=Q.Of(39,2)};
        var r=ScheduleSolver.Solve(Read(Model(p)));
        var f=Assert.Single(r.Verdict!.ConditionForecasts!);
        Assert.Equal(Q.Of(11,2),f.ThresholdOffsetSeconds);Assert.Equal(5,f.MaintenanceDeadlineSeconds);
        var overdue=ScheduleSolver.Solve(Read(Model(Policy() with{Threshold=14})));
        Assert.Equal("ProvenInfeasible",overdue.Status);Assert.Equal("Overdue",Assert.Single(overdue.Verdict!.ConditionForecasts!).Status);
    }
    [Fact]
    public void NoCrossingAndMaximumObservedRate()
    {
        var p=Policy() with{Readings=[new(-4,16),new(-2,15),new(0,14)]};
        var r=ScheduleSolver.Solve(Read(Model(p)));
        Assert.Equal("ProvenOptimal",r.Status);Assert.Single(r.Evidence!.Placements);
        Assert.Equal("NoCrossingWithinDeclaredHorizon",Assert.Single(r.Verdict!.ConditionForecasts!).Status);
        p=Policy() with{Readings=[new(-4,6),new(-2,12),new(0,14)]};
        var q=ScheduleSolver.Solve(Read(Model(p)));
        Assert.Equal(Q.Of(3),Assert.Single(q.Verdict!.ConditionForecasts!).RatePerSecond);
        Assert.Equal(Q.Of(2),q.Verdict.ConditionForecasts![0].ThresholdOffsetSeconds);
    }
    [Fact]
    public void RefuseStaleFutureSparseAndUndocumentedData()
    {
        var p=Policy();
        Assert.Throws<NotSupportedException>(()=>Read(Model(p with{Readings=[new(-5,10),new(-3,12),new(-1,14)]})));
        Assert.Throws<NotSupportedException>(()=>Read(Model(p with{ForecastSeconds=11})));
        Assert.Throws<StudyException>(()=>Read(Model(p with{Readings=[new(-4,10),new(-2,12),new(1,14)]})));
        Assert.Throws<StudyException>(()=>Read(Model(p with{Readings=[new(-4,10),new(-4,12),new(0,14)]})));
        Assert.Throws<StudyException>(()=>Read(Model(p with{MaximumGapSeconds=1})));
        Assert.Throws<StudyException>(()=>Read(Model(p with{PolicySource=""})));
        Assert.Throws<StudyException>(()=>Read(Model(p with{Readings=[new(-2,12),new(0,14)]})));
    }
    [Fact]
    public void MissingQualifiedWorkerProvesInfeasible()
    {
        var m=Model(Policy());m=m with{Workers=[new("w",["press"],[new(0,12)])]};
        var r=ScheduleSolver.Solve(Read(m));
        Assert.Equal("ProvenInfeasible",r.Status);
        Assert.Equal(6,Assert.Single(r.Verdict!.ConditionForecasts!).MaintenanceDeadlineSeconds);
    }
}
