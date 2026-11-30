using WowDi.IndustrialPlanning;
using WowDi.Runtime.Governance;
using WowDi.Solver.Contracts;
using Xunit;
using static WowDi.Cli.Tests.IndustrialPlanningTests;

namespace WowDi.Cli.Tests;
public sealed class IndustrialGovernedTests
{
    [Theory]
    [InlineData("ProvenInfeasible")]
    [InlineData("VerifiedFeasible")]
    public void NullableIndependentVerdictRoundTrips(string status)
    {
        var reply=new IndustrialWorkerReply(status,null,new string('a',64),new string('b',64),Verdict:new(status));
        Assert.Equal(reply,StudyWire.Decode<IndustrialWorkerReply>(StudyWire.Encode(reply)));
    }
    [Fact]
    public async Task DisabledAndUnavailableWorkersNeverRunOrSave()
    {
        var bytes=StudyWire.ReadFile(Path.Combine(Samples,"factory.json"));
        var target=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".json");
        foreach(bool enabled in new[]{false,true})
        {
            var r=await new GovernedStudy(new(enabled,"","","","")).ExecuteAsync(bytes,target,"demo","test","min-cost",
                new(1,256L*1024*1024,TimeSpan.FromSeconds(30)),false);
            Assert.Equal("Unsupported",r.Status);Assert.Equal(0,r.WorkersStarted);Assert.False(r.Saved);Assert.False(File.Exists(target));
        }
    }
    [Fact]
    public async Task CliRequiresExplicitTenantAndRunBeforeWorker()
    {
        using var output=new StringWriter();using var error=new StringWriter();
        var target=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".json");
        var code=await CliApplication.RunAsync(["study","solve",Path.Combine(Samples,"factory.json"),"--evidence",target,"--governed"],output,error);
        Assert.Equal(2,code);Assert.Contains("trusted-tenant",output.ToString());Assert.False(File.Exists(target));
    }
}
