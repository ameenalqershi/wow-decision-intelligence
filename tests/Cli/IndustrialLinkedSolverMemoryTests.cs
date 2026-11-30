using WowDi.IndustrialPlanning;
using WowDi.Research.Sparse;
using Xunit;
namespace WowDi.Cli.Tests;

public sealed class IndustrialLinkedSolverMemoryTests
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
    [Fact] public void SuffixReuseAndColdSolveAgreeAcrossRevisions()
    {
        var d=Fixture();var m=LinkedSolverMemory.Capture(Read(d),10);
        for(int price=2;price<=8;price++)
        {
            var s=Read(Change(d,"slow0",price,"r"+price));var r=m.Solve(s);var cold=StudySolver.Solve(s);
            Assert.Equal(10,r.ReusedGroups);Assert.Equal(980,r.ReusedTransitions);Assert.Equal(196,r.ExecutedTransitions);
            Assert.Equal(cold.Status,r.Run.Status);Assert.Equal(cold.Result!.Objective,r.Run.Result!.Objective);
            Assert.Equal(cold.Result.LowerBound,r.Run.Result.LowerBound);
            Assert.Equal(StudyWire.Encode(r.Run.Result),StudyWire.Encode(StudyVerifier.Verify(s,r.Run.Evidence!)));
            Assert.Equal(s.SourceSha256,r.Run.Evidence!.SourceSha256);
        }
    }
    [Fact] public void ChangedSuffixAndCapacityInvalidateCache()
    {
        var d=Fixture();var m=LinkedSolverMemory.Capture(Read(d),10);
        foreach(var revised in new[]{Change(d,"slow11",8,"r2"),d with{RevisionId="r3",Planning=d.Planning! with{Capacities=[d.Planning.Capacities![0] with{Limit=4},d.Planning.Capacities[1]]}}})
        {
            var s=Read(revised);var r=m.Solve(s);var cold=StudySolver.Solve(s);
            Assert.Equal(0,r.ReusedGroups);Assert.Equal(0,r.ReusedTransitions);
            Assert.Equal(cold.Result!.Objective,r.Run.Result!.Objective);Assert.Equal(cold.Result.LowerBound,r.Run.Result.LowerBound);
        }
    }
    [Fact] public void InfeasibleRevisionAndIdentityGuards()
    {
        var d=Fixture();var s=Read(d);var m=LinkedSolverMemory.Capture(s,10);
        var impossible=d with{RevisionId="r2",Planning=d.Planning! with{Activities=d.Planning.Activities.Select(a=>a.Id=="slow0"?a with{Uses=[new("r0","slot",D,7)]}:a.Id=="fast0"?a with{Uses=[new("r0","slot",D,7)]}:a).ToArray()}};
        var target=Read(impossible);var r=m.Solve(target);
        Assert.Equal(10,r.ReusedGroups);Assert.Equal("ProvenInfeasible",r.Run.Status);
        Assert.Equal("ProvenInfeasible",StudyVerifier.Verify(target,r.Run.Evidence!).Status);
        Assert.Throws<StudyException>(()=>LinkedSolverMemory.Capture(s,13));
        Assert.Throws<StudyException>(()=>m.Solve(s));
        Assert.Throws<StudyException>(()=>m.Solve(Read(d with{TenantId="other",RevisionId="r3"})));
        using var cancel=new CancellationTokenSource();cancel.Cancel();
        Assert.Throws<OperationCanceledException>(()=>m.Solve(target,cancel.Token));
    }
}
