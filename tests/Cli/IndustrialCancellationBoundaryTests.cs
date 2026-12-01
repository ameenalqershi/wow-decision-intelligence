using WowDi.IndustrialPlanning;
using Xunit;
using static WowDi.Cli.Tests.IndustrialPlanningTests;

namespace WowDi.Cli.Tests;

public sealed class IndustrialCancellationBoundaryTests
{
    [Fact]
    public void CancelledVerifierDoesNotInspectInvalidProof()
    {
        var study=IndustrialStudy.Read(StudyWire.ReadFile(Path.Combine(Samples,"integer-proof","mixed.json")));
        var proof=StudySolver.Solve(study).Evidence!;
        using var ct=new CancellationTokenSource();ct.Cancel();
        // Cancellation must take precedence over even malformed identity or null maps.
        Assert.ThrowsAny<OperationCanceledException>(()=>StudyVerifier.Verify(study,proof with{SourceSha256=new string('0',64)},ct.Token));
        Assert.ThrowsAny<OperationCanceledException>(()=>StudyVerifier.Verify(study,proof with{Decisions=null!},ct.Token));
        Assert.ThrowsAny<OperationCanceledException>(()=>StudyVerifier.Verify(study,proof,ct.Token));
    }

    [Theory]
    [InlineData("mixed")]
    [InlineData("integer")]
    [InlineData("infeasible")]
    public void CancelledSolveCannotReturnAProof(string name)
    {
        var study=IndustrialStudy.Read(StudyWire.ReadFile(Path.Combine(Samples,"integer-proof",name+".json")));
        using var ct=new CancellationTokenSource();ct.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(()=>StudySolver.Solve(study,token:ct.Token));
    }

    [Fact]
    public void CancelledPublicationDoesNotOpenMissingDirectoryOrTouchExistingEvidence()
    {
        var dir=Directory.CreateTempSubdirectory("wowdi-cancel-");
        try
        {
            byte[] prior=[1,2,3];byte[] proposed=[4,5,6];
            string existing=Path.Combine(dir.FullName,"existing.json"), fresh=Path.Combine(dir.FullName,"fresh.json");
            File.WriteAllBytes(existing,prior);
            using var ct=new CancellationTokenSource();ct.Cancel();
            Assert.ThrowsAny<OperationCanceledException>(()=>StudyWire.SaveNew(Path.Combine(dir.FullName,"absent","proof.json"),proposed,ct.Token));
            Assert.ThrowsAny<OperationCanceledException>(()=>StudyWire.SaveNew(existing,proposed,ct.Token));
            Assert.ThrowsAny<OperationCanceledException>(()=>StudyWire.SaveNew(fresh,proposed,ct.Token));
            Assert.Equal(prior,File.ReadAllBytes(existing));Assert.False(File.Exists(fresh));
            Assert.Single(dir.GetFiles());
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task ConcurrentPublishersCannotOverwriteCommittedEvidence()
    {
        var dir=Directory.CreateTempSubdirectory("wowdi-publish-");
        try
        {
            string path=Path.Combine(dir.FullName,"proof.json");
            byte[] a=Enumerable.Repeat((byte)17,2*1024*1024).ToArray();
            byte[] b=Enumerable.Repeat((byte)34,2*1024*1024).ToArray();
            using var gate=new Barrier(2);
            Task<bool> Publish(byte[] value)=>Task.Run(()=>{
                if(!gate.SignalAndWait(TimeSpan.FromSeconds(15)))throw new TimeoutException();
                try { StudyWire.SaveNew(path,value,CancellationToken.None);return true; }
                catch(IOException) { return false; }
            });
            var results=await Task.WhenAll(Publish(a),Publish(b));
            Assert.Single(results,v=>v);
            Assert.Equal(results[0]?a:b,File.ReadAllBytes(path));
            Assert.Throws<IOException>(()=>StudyWire.SaveNew(path,[99],CancellationToken.None));
            Assert.Equal(results[0]?a:b,File.ReadAllBytes(path));
            Assert.Single(dir.GetFiles());
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task CancelledCliCannotPublishEvidenceOrClaimSuccess()
    {
        var dir=Directory.CreateTempSubdirectory("wowdi-cli-cancel-");
        try
        {
            string target=Path.Combine(dir.FullName,"proof.json");
            using var ct=new CancellationTokenSource();ct.Cancel();
            using var output=new StringWriter();using var error=new StringWriter();
            int code=await CliApplication.RunAsync(["study","solve",Path.Combine(Samples,"integer-proof","mixed.json"),"--evidence",target,"--format","json"],output,error,ct.Token);
            Assert.Equal((int)CliExitCode.Cancelled,code);
            Assert.DoesNotContain("ProvenOptimal",output.ToString());
            Assert.Empty(dir.GetFiles());
        }
        finally { dir.Delete(true); }
    }
}
