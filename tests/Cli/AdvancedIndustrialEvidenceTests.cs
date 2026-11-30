using System.Text.Json;
using WowDi.IndustrialPlanning;
using Xunit;
namespace WowDi.Cli.Tests;
public sealed class AdvancedIndustrialEvidenceTests
{
    private static async Task<(int Code,string Text)> Run(params string[] args)
    {
        using var output=new StringWriter();using var error=new StringWriter();
        var code=await CliApplication.RunAsync(args,output,error);
        return(code,output.ToString()+" "+error.ToString());
    }
    private static string Id(string text)
    {
        using var j=JsonDocument.Parse(text.Trim());using var d=JsonDocument.Parse(j.RootElement.GetProperty("payload").GetProperty("fields").GetProperty("details").GetString()!);
        return d.RootElement.GetProperty("key").GetProperty("evidenceId").GetString()!;
    }
    [Theory]
    [InlineData("schedule","IndustrialScheduling","factory.json","press-cell")]
    [InlineData("joint","IndustrialJoint","factory.json","joint-cell")]
    [InlineData("policy","IndustrialJoint","policy.json","joint-cell")]
    public async Task AdvancedProfilesPersistReplayAndRefuseStaleSource(string profile,string folder,string file,string model)
    {
        var root=Directory.CreateTempSubdirectory("advanced-evidence-");
        try
        {
            var source=Path.Combine(IndustrialPlanningTests.Samples,"..",folder,file);
            var proof=Path.Combine(root.FullName,"proof.json");var db=Path.Combine(root.FullName,"evidence.sqlite");
            var solved=await Run("study",profile+"-solve",source,"--evidence",proof);Assert.True(solved.Code==0,solved.Text);
            async Task<(int Code,string Text)> Archive(string p= "",string tenant="demo")=>await Run("study","archive-advanced",source,"--profile",p==""?profile:p,"--database",db,"--tenant",tenant,"--run-id","run","--evidence",proof,"--format","json");
            var a=await Archive();Assert.True(a.Code==0,a.Text);var id=Id(a.Text);
            var retry=await Archive();Assert.Equal(id,Id(retry.Text));
            var restored=Path.Combine(root.FullName,"restored.sqlite");File.Copy(db,restored);
            async Task<(int Code,string Text)> Replay(string path,string tenant="demo")=>await Run("study","replay-advanced",path,"--profile",profile,"--database",restored,"--tenant",tenant,"--run-id","run","--evidence-id",id,"--format","json");
            var replay=await Replay(source);Assert.True(replay.Code==0,replay.Text);Assert.Equal(id,Id(replay.Text));
            Assert.Contains(model,replay.Text);Assert.Equal(4,(await Replay(source,"other")).Code);
            Assert.Equal(4,(await Archive(profile=="joint"?"policy":"joint")).Code);
            var modified=Path.Combine(root.FullName,"modified.json");File.WriteAllText(modified,File.ReadAllText(source)+"\n");
            Assert.Equal(4,(await Replay(modified)).Code);
            using(var connection=new Microsoft.Data.Sqlite.SqliteConnection("Data Source="+restored+";Pooling=False"))
            {
                connection.Open();using var cmd=connection.CreateCommand();cmd.CommandText="UPDATE industrial_evidence SET assessment=x'01'";
                Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(()=>cmd.ExecuteNonQuery());
                cmd.CommandText="DROP TRIGGER industrial_evidence_no_update; UPDATE industrial_evidence SET assessment=x'01'";cmd.ExecuteNonQuery();
            }
            Assert.Equal(4,(await Replay(source)).Code);
        }
        finally{root.Delete(true);}
    }
}
