using WowDi.IndustrialPlanning;
using WowDi.Research.Sparse;
using Xunit;
namespace WowDi.Cli.Tests;

public sealed class IndustrialLinkedCheckpointTests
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
    static byte[] Rewrite(byte[] bytes,Action<System.Text.Json.Nodes.JsonObject> change)
    {
        var node=System.Text.Json.Nodes.JsonNode.Parse(bytes)!.AsObject();
        change(node);return System.Text.Encoding.UTF8.GetBytes(node.ToJsonString());
    }
    [Fact] public void PortableCheckpointReusesSuffixAndMatchesColdProof()
    {
        var d=Fixture();var bytes=LinkedSolverMemory.Capture(Read(d),10).Export();
        var next=Read(Change(d,"slow0",8,"r2"));
        var r=LinkedSolverMemory.RestoreSolve(next,bytes);
        var cold=StudySolver.Solve(next);
        Assert.Equal("ReusedAndIndependentlyVerified",r.CacheStatus);
        Assert.Equal(10,r.Resolve.ReusedGroups);
        Assert.Equal(cold.Result!.Objective,r.Resolve.Run.Result!.Objective);
        Assert.Equal(StudyWire.Encode(r.Resolve.Run.Result),StudyWire.Encode(StudyVerifier.Verify(next,r.Resolve.Run.Evidence!)));
        Assert.Equal(next.SourceSha256,r.Resolve.Run.Evidence!.SourceSha256);
    }
    [Fact] public void TamperedTableCannotAssertFalseInfeasibilityOrOptimality()
    {
        var d=Fixture();var bytes=LinkedSolverMemory.Capture(Read(d),10).Export();
        var next=Read(Change(d,"slow0",8,"r2"));var cold=StudySolver.Solve(next);
        var falseInfeasible=Rewrite(bytes,n=>{var a=n["tail"]!.AsArray();for(int i=0;i<a.Count;i++)a[i]=null;});
        var badChoices=Rewrite(bytes,n=>{var a=n["choices"]!.AsArray();for(int i=0;i<a.Count;i++)a[i]=Convert.ToBase64String(new byte[49]);});
        var expensiveChoices=Rewrite(bytes,n=>{var a=n["choices"]!.AsArray();for(int i=0;i<a.Count;i++)a[i]=Convert.ToBase64String(Enumerable.Repeat((byte)2,49).ToArray());});
        foreach(var candidate in new[]{falseInfeasible,badChoices,expensiveChoices})
        {
            var r=LinkedSolverMemory.RestoreSolve(next,candidate);
            Assert.Equal("CandidateRejected",r.CacheStatus);Assert.Equal(0,r.Resolve.ReusedGroups);
            Assert.Equal("ProvenOptimal",r.Resolve.Run.Status);Assert.Equal(cold.Result!.Objective,r.Resolve.Run.Result!.Objective);
        }
    }
    [Fact] public void ScopeVersionShapeAndCancellationAreEnforced()
    {
        var d=Fixture();var baseStudy=Read(d);var bytes=LinkedSolverMemory.Capture(baseStudy,10).Export();
        var next=Read(Change(d,"slow0",8,"r2"));
        Assert.Equal("Incompatible",LinkedSolverMemory.RestoreSolve(next,Rewrite(bytes,n=>n["build"]="other")).CacheStatus);
        Assert.Equal("Incompatible",LinkedSolverMemory.RestoreSolve(Read(Change(d,"slow11",8,"r3")),bytes).CacheStatus);
        Assert.Equal("InvalidShape",LinkedSolverMemory.RestoreSolve(next,Rewrite(bytes,n=>n["choices"]!.AsArray().Clear())).CacheStatus);
        Assert.Throws<StudyException>(()=>LinkedSolverMemory.RestoreSolve(baseStudy,bytes));
        Assert.Throws<StudyException>(()=>LinkedSolverMemory.RestoreSolve(Read(d with{TenantId="other",RevisionId="r2"}),bytes));
        using var c=new CancellationTokenSource();c.Cancel();
        Assert.Throws<OperationCanceledException>(()=>LinkedSolverMemory.RestoreSolve(next,bytes,c.Token));
    }
}
