using WowDi.IndustrialPlanning;
using WowDi.Research.Sparse;
using Xunit;
namespace WowDi.Cli.Tests;

public sealed class IndustrialLinkedMemoryTests
{
    static readonly DateOnly D=new(2026,12,1);
    static StudyData Fixture()
    {
        var orders=Enumerable.Range(0,12).Select(i=>new Order("o"+i,"part"+i,"ea",D,1)).ToArray();
        var activities=orders.SelectMany((o,i)=>new[]{
            new Activity("fast"+i,"purchase",D,1,[new(o.Item,"ea",D,1)],Integer:true,
                Uses:[new("r0","slot",D,1),new("r1","slot",D,1)],Costs:new(){{"raw",1}}),
            new Activity("slow"+i,"purchase",D,1,[new(o.Item,"ea",D,1)],Integer:true,Costs:new(){{"raw",5}})}).ToArray();
        return new("wowdi.industrial-planning/1","demo","memory","r1",orders,"USD",
            new(activities,[new("r0","slot",D,6),new("r1","slot",D,6)],LinkedCapacityProof:true));
    }
    static IndustrialStudy Read(StudyData d)=>IndustrialStudy.Read(StudyWire.Encode(d));
    static StudyData Change(StudyData d,string id,int cost,string revision)=>d with{RevisionId=revision,
        Planning=d.Planning! with{Activities=d.Planning.Activities.Select(a=>a.Id==id?a with{Costs=new(){{"raw",cost}}}:a).ToArray()}};
    [Fact] public void VerifiedPrefixReusedAcrossRevisionsWithSameExactVerdict()
    {
        var d=Fixture();var baseline=Read(d);var proof=StudySolver.Solve(baseline).Evidence!;
        var memory=VerifiedLinkedMemory.Capture(baseline,proof,10);
        for(int price=6;price<=9;price++)
        {
            var s=Read(Change(d,"slow11",price,"r"+price));var run=StudySolver.Solve(s);
            var r=memory.Replay(s,run.Evidence!);
            Assert.Equal(10,r.ReusedGroups);Assert.True(r.ReusedTransitions>0);
            Assert.Equal(run.Result!.Objective,r.Verdict.Objective);Assert.Equal(run.Result.LowerBound,r.Verdict.LowerBound);
            Assert.Equal(run.Result.CheckedAssignments,r.Verdict.CheckedAssignments);
            Assert.Equal(r.Verdict.CheckedAssignments,r.ExecutedTransitions+r.ReusedTransitions);
            Assert.True(r.ExecutedTransitions<r.ReusedTransitions);
            Assert.Equal(StudyWire.Encode(run.Result),StudyWire.Encode(r.Verdict));
        }
    }
    [Fact] public void ChangedPrefixOrCapacityForcesFullReplay()
    {
        var d=Fixture();var s=Read(d);var memory=VerifiedLinkedMemory.Capture(s,StudySolver.Solve(s).Evidence!,10);
        foreach(var changed in new[]{Change(d,"slow0",8,"r2"),d with{RevisionId="r3",Planning=d.Planning! with{Capacities=[d.Planning.Capacities![0] with{Limit=4},d.Planning.Capacities[1]]}}})
        {
            var next=Read(changed);var r=StudySolver.Solve(next);var replay=memory.Replay(next,r.Evidence!);
            Assert.Equal(0,replay.ReusedGroups);Assert.Equal(0,replay.ReusedTransitions);
            Assert.Equal(r.Result!.CheckedAssignments,replay.ExecutedTransitions);
            Assert.Equal(StudyWire.Encode(r.Result),StudyWire.Encode(replay.Verdict));
        }
    }
    [Fact] public void ForgedBaselineRevisedProofAndCrossTenantAreRejected()
    {
        var d=Fixture();var s=Read(d);var p=StudySolver.Solve(s).Evidence!;
        Assert.Throws<StudyException>(()=>VerifiedLinkedMemory.Capture(s,p with{SourceSha256="fake"},10));
        Assert.Throws<StudyException>(()=>VerifiedLinkedMemory.Capture(s,p with{Witness="linked-capacity-infeasibility",Decisions=[]},10));
        Assert.Throws<StudyException>(()=>VerifiedLinkedMemory.Capture(s,p,13));
        var memory=VerifiedLinkedMemory.Capture(s,p,10);
        var next=Read(Change(d,"slow11",8,"r2"));var proof=StudySolver.Solve(next).Evidence!;
        Assert.Throws<StudyException>(()=>memory.Replay(next,p));
        Assert.Throws<StudyException>(()=>memory.Replay(next,proof with{Witness="linked-capacity-infeasibility",Decisions=[]}));
        var other=Read(d with{TenantId="other",RevisionId="r3"});
        Assert.Throws<StudyException>(()=>memory.Replay(other,StudySolver.Solve(other).Evidence!));
        using var cancel=new CancellationTokenSource();cancel.Cancel();
        Assert.Throws<OperationCanceledException>(()=>memory.Replay(next,proof,cancel.Token));
    }
}
