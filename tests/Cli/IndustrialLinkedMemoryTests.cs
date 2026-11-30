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
    [Fact] public void DiskSnapshotRevalidatesEveryStateAndMatchesColdReplay()
    {
        var d=Fixture();var old=Read(d);var oldProof=StudySolver.Solve(old).Evidence!;
        var raw=VerifiedLinkedSnapshot.Capture(old,oldProof,"demo",10);
        var snapshot=StudyWire.Decode<LinkedSnapshot>(raw);
        Assert.NotEmpty(snapshot.States);
        var next=Read(Change(d,"slow11",8,"r2"));var run=StudySolver.Solve(next);
        var r=VerifiedLinkedSnapshot.RestoreReplay(old,next,run.Evidence!,raw,"demo",10);
        Assert.True(r.PrefixMatched);Assert.Equal(10,r.Replay.ReusedGroups);
        Assert.Equal(snapshot.Transitions,r.RevalidatedTransitions);
        Assert.Equal(r.RevalidatedTransitions,r.Replay.ReusedTransitions);
        Assert.Equal(run.Result!.CheckedAssignments,r.RevalidatedTransitions+r.Replay.ExecutedTransitions);
        Assert.Equal(StudyWire.Encode(run.Result),StudyWire.Encode(r.Replay.Verdict));
        var changed=Read(Change(d,"slow0",8,"r3"));var c=StudySolver.Solve(changed);
        var fallback=VerifiedLinkedSnapshot.RestoreReplay(old,changed,c.Evidence!,raw,"demo",10);
        Assert.False(fallback.PrefixMatched);Assert.Equal(0,fallback.Replay.ReusedGroups);
        Assert.Equal(StudyWire.Encode(c.Result),StudyWire.Encode(fallback.Replay.Verdict));
    }
    [Fact] public void DiskSnapshotRejectsForgedCoverageCostAndScope()
    {
        var d=Fixture();var old=Read(d);var proof=StudySolver.Solve(old).Evidence!;
        var raw=VerifiedLinkedSnapshot.Capture(old,proof,"demo",10);
        var s=StudyWire.Decode<LinkedSnapshot>(raw);
        var next=Read(Change(d,"slow11",8,"r2"));var p=StudySolver.Solve(next).Evidence!;
        foreach(var bad in new[]{
            s with{VerifierBuild="old-build"},s with{Schema="old-schema"},
            s with{TenantId="other"},s with{ModelId="other"},s with{RevisionId="r0"},
            s with{SourceSha256="fake"},s with{PrefixGroups=9},s with{Transitions=s.Transitions+1},
            s with{States=s.States[..^1]},s with{States=[..s.States,s.States[^1]]},
            s with{States=[s.States[0] with{Cost=s.States[0].Cost-1},..s.States[1..]]},
            s with{States=[..s.States.Reverse()]}
        })
            Assert.Throws<StudyException>(()=>VerifiedLinkedSnapshot.RestoreReplay(old,next,p,StudyWire.Encode(bad),"demo",10));
        Assert.Throws<StudyException>(()=>VerifiedLinkedSnapshot.RestoreReplay(old,next,p,raw,"other",10));
        Assert.Throws<StudyException>(()=>VerifiedLinkedSnapshot.RestoreReplay(old,next,p,raw,"demo",9));
        Assert.Throws<StudyException>(()=>VerifiedLinkedSnapshot.RestoreReplay(Read(d with{RevisionId="r0"}),next,p,raw,"demo",10));
        Assert.Throws<StudyException>(()=>VerifiedLinkedSnapshot.RestoreReplay(old,next,proof,raw,"demo",10));
        Assert.Throws<StudyException>(()=>VerifiedLinkedSnapshot.Capture(old,proof with{SourceSha256="fake"},"demo",10));
        Assert.Throws<StudyException>(()=>VerifiedLinkedSnapshot.Capture(old,proof,"other",10));
        using var cancel=new CancellationTokenSource();cancel.Cancel();
        Assert.Throws<OperationCanceledException>(()=>VerifiedLinkedSnapshot.RestoreReplay(old,next,p,raw,"demo",10,cancel.Token));
    }
    [Fact] public void RestoredHandleReusesVerifiedPrefixAcrossMultipleRevisions()
    {
        var d=Fixture();var old=Read(d);var proof=StudySolver.Solve(old).Evidence!;
        var raw=VerifiedLinkedSnapshot.Capture(old,proof,"demo",10);
        var handle=VerifiedLinkedSnapshot.Restore(old,raw,"demo",10);
        long cold=0,actual=handle.RevalidatedTransitions;
        for(int i=0;i<4;i++)
        {
            var next=Read(Change(d,"slow11",6+i,"batch"+i));var run=StudySolver.Solve(next);
            var replay=handle.Replay(next,run.Evidence!);
            Assert.Equal(10,replay.ReusedGroups);
            Assert.Equal(StudyWire.Encode(run.Result),StudyWire.Encode(replay.Verdict));
            cold+=run.Result!.CheckedAssignments!.Value;actual+=replay.ExecutedTransitions;
        }
        Assert.True(actual<cold);
        Assert.Throws<StudyException>(()=>handle.Replay(old,proof));
    }
    [Fact] public void HostPinnedAuthorityRejectsRollbackOfEntireUntrustedBundle()
    {
        var d=Fixture();var old=Read(d);var oldProof=StudySolver.Solve(old).Evidence!;
        var prior=Read(Change(d,"slow11",6,"r2"));var priorProof=StudySolver.Solve(prior).Evidence!;
        var current=Read(Change(d,"slow11",8,"r3"));var currentProof=StudySolver.Solve(current).Evidence!;
        var earlierMemory=VerifiedLinkedSnapshot.Capture(old,oldProof,"demo",10);
        var currentMemory=VerifiedLinkedSnapshot.Capture(prior,priorProof,"demo",10);
        var previous=new LinkedRevisionAuthority("wowdi.linked-revision-authority/1","demo","memory",1,
            "r1",old.SourceSha256,"r2",prior.SourceSha256,StudyWire.Hash(earlierMemory),10);
        var now=new LinkedRevisionAuthority("wowdi.linked-revision-authority/1","demo","memory",2,
            "r2",prior.SourceSha256,"r3",current.SourceSha256,StudyWire.Hash(currentMemory),10);
        var raw=StudyWire.Encode(now);string pin=StudyWire.Hash(raw);
        var valid=LinkedRevisionReplay.Replay(prior,current,currentProof,currentMemory,raw,"demo",pin);
        Assert.Equal(2,valid.Generation);Assert.Equal(pin,valid.AuthoritySha256);
        Assert.Equal(10,valid.Result.Replay.ReusedGroups);
        Assert.Equal(StudyWire.Encode(StudyVerifier.Verify(current,currentProof)),StudyWire.Encode(valid.Result.Replay.Verdict));
        // The historical bundle is still mathematically valid but is not the authorized current operation.
        var previousRaw=StudyWire.Encode(previous);
        Assert.Equal("ProvenOptimal",VerifiedLinkedSnapshot.RestoreReplay(old,prior,priorProof,earlierMemory,"demo",10).Replay.Verdict.Status);
        Assert.Throws<StudyException>(()=>LinkedRevisionReplay.Replay(old,prior,priorProof,earlierMemory,previousRaw,"demo",pin));
        Assert.Throws<StudyException>(()=>LinkedRevisionReplay.Replay(prior,current,currentProof,currentMemory,raw,"other",pin));
        Assert.Throws<StudyException>(()=>LinkedRevisionReplay.Replay(old,current,currentProof,currentMemory,raw,"demo",pin));
        Assert.Throws<StudyException>(()=>LinkedRevisionReplay.Replay(prior,current,priorProof,currentMemory,raw,"demo",pin));
        Assert.Throws<StudyException>(()=>LinkedRevisionReplay.Replay(prior,current,currentProof,earlierMemory,raw,"demo",pin));
        Assert.Throws<StudyException>(()=>LinkedRevisionReplay.Replay(prior,current,currentProof,currentMemory,StudyWire.Encode(now with{Generation=3}),"demo",pin));
        // Even a pinned document does not waive mathematical or source verification.
        foreach(var changed in new[]{
            now with{Generation=0},now with{TenantId="other"},now with{ModelId="wrong"},
            now with{BaselineSourceSha256="fake"},now with{TargetSourceSha256="fake"},
            now with{TargetRevisionId="r2"},now with{SnapshotSha256="fake"},
            now with{PrefixGroups=9},now with{Schema="old"}
        })
        {
            var bad=StudyWire.Encode(changed);
            Assert.Throws<StudyException>(()=>LinkedRevisionReplay.Replay(prior,current,currentProof,currentMemory,bad,"demo",StudyWire.Hash(bad)));
        }
        var memory=StudyWire.Decode<LinkedSnapshot>(currentMemory);
        var forged=StudyWire.Encode(memory with{States=memory.States[..^1]});
        var forgedAuthority=StudyWire.Encode(now with{SnapshotSha256=StudyWire.Hash(forged)});
        Assert.Throws<StudyException>(()=>LinkedRevisionReplay.Replay(prior,current,currentProof,forged,forgedAuthority,"demo",StudyWire.Hash(forgedAuthority)));
        using var cancel=new CancellationTokenSource();cancel.Cancel();
        Assert.Throws<OperationCanceledException>(()=>LinkedRevisionReplay.Replay(prior,current,currentProof,currentMemory,raw,"demo",pin,cancel.Token));
    }
}
