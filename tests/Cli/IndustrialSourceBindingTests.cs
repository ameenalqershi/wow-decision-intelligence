using System.Text.Json;
using System.Text.Json.Nodes;
using WowDi.IndustrialPlanning;
using WowDi.Research.Sparse;
using Xunit;

namespace WowDi.Cli.Tests;

public sealed class IndustrialSourceBindingTests : IDisposable
{
    private readonly DirectoryInfo dir=Directory.CreateTempSubdirectory("wowdi-industrial-origin-");
    private string PathOf(string n)=>Path.Combine(dir.FullName,n);
    private void Write(string n,string value)=>File.WriteAllText(PathOf(n),value);
    private string Manifest(UnitConversion[]? units=null,CurrencyConversion[]? currencies=null)
    {
        var m=new CsvManifest("wowdi.industrial-erp/1","tenant","factory","r1",
            [new("orders","orders.csv",new(){["id"]="ID",["item"]="صنف",["unit"]="Unit",["day"]="Date",["quantity"]="Qty",["minimumDelivery"]="Min",["shortfallPenalty"]="Penalty",["currency"]="Currency"}),
             new("activities","activities.csv",new(){["id"]="ID",["maximum"]="Max"},new(){["kind"]="purchase",["day"]="2026-11-02"}),
             new("flows","flows.csv",new(){["activity"]="ID",["item"]="Item",["unit"]="Unit",["amount"]="Amount"},new(){["day"]="2026-11-02"}),
             new("costs","costs.csv",new(){["activity"]="ID",["rate"]="Price",["currency"]="Currency"},new(){["category"]="raw"})],
            "USD",units,currencies);
        File.WriteAllBytes(PathOf("mapping.json"),StudyWire.Encode(m));return PathOf("mapping.json");
    }
    private void Input()
    {
        Write("orders.csv","ID,صنف,Unit,Date,Qty,Min,Penalty,Currency,Note\nO,part,carton,2026-11-02,2,1,60,EUR,original\n");
        Write("activities.csv","ID,Max\nbuy,24\n");
        Write("flows.csv","ID,Item,Unit,Amount\nbuy,part,ea,1\n");
        Write("costs.csv","ID,Price,Currency\nbuy,1,EUR\n");
    }
    private static readonly DateOnly Day=new(2026,11,2);
    private static readonly UnitConversion[] Units=[new("part","carton","ea",12,Day,null,"approved packaging specification 4")];
    private static readonly CurrencyConversion[] Currencies=[new("EUR","USD",Q.Of(3,2),Day,null,"approved treasury rate 7")];
    private static async Task<(int Code,string Text)> Run(params string[] args)
    {
        using var stdout=new StringWriter();using var stderr=new StringWriter();
        int code=await CliApplication.RunAsync(args,stdout,stderr);
        return(code,stdout.ToString()+" "+stderr.ToString());
    }
    [Fact]
    public async Task ErpToActualCliAndIndependentReplayRejectsEvenUnmappedSourceChange()
    {
        Input();string m=Manifest(Units,Currencies);
        var imported=StudyWire.Decode<StudyData>(ErpImport.Import(m));
        Assert.Equal(Q.Of(24),imported.Orders[0].Quantity);
        Assert.Equal(Q.Of(12),imported.Orders[0].MinimumDelivery);
        Assert.Equal(Q.Of(15,2),imported.Orders[0].ShortfallPenalty);
        Assert.Equal(Q.Of(3,2),imported.Planning!.Activities[0].Costs!["raw"]);
        Assert.Equal("ea",imported.Orders[0].Unit);
        Assert.Equal(4,imported.ErpOrigin!.Files.Length);
        Assert.Equal("approved treasury rate 7",imported.ErpOrigin.CurrencyConversions![0].Source);
        var solve=await Run("study","solve-erp",m,"--evidence",PathOf("proof.json"));
        Assert.Equal(0,solve.Code);Assert.Contains("ProvenOptimal",solve.Text);
        var verify=await Run("study","verify-erp",m,"--evidence",PathOf("proof.json"));
        Assert.Equal(0,verify.Code);
        var proof=StudyWire.Decode<StudyEvidence>(File.ReadAllBytes(PathOf("proof.json")));
        var report=StudyReport.Build(IndustrialStudy.Read(ErpImport.Import(m)),proof);
        Assert.Equal(Q.Of(36),report.Verdict.Objective);
        Assert.Equal(Q.Of(36),report.Verdict.CashSpend);
        Assert.Equal(Q.Zero,report.Verdict.ShortfallPenalty);
        Assert.Equal(Q.Of(24),report.Orders![0].Delivered);
        Write("orders.csv",File.ReadAllText(PathOf("orders.csv")).Replace("original","changed"));
        Assert.Equal(4,(await Run("study","verify-erp",m,"--evidence",PathOf("proof.json"))).Code);
        var sameMath=StudySolver.Solve(IndustrialStudy.Read(ErpImport.Import(m)));
        Assert.Equal(Q.Of(36),sameMath.Result!.Objective);
    }
    [Fact]
    public void RefuseMissingExpiredAmbiguousConversionsAndReportMissingPrices()
    {
        Input();
        Assert.Throws<StudyException>(()=>ErpImport.Import(Manifest()));
        Assert.Throws<StudyException>(()=>ErpImport.Import(Manifest(Units)));
        Assert.Throws<StudyException>(()=>ErpImport.Import(Manifest([Units[0] with{EffectiveFrom=Day.AddDays(1)}],Currencies)));
        Assert.Throws<StudyException>(()=>ErpImport.Import(Manifest(Units,[Currencies[0] with{EffectiveFrom=Day.AddDays(1)}])));
        Assert.Throws<StudyException>(()=>ErpImport.Import(Manifest([Units[0],Units[0]],Currencies)));
        var m=Manifest(Units,Currencies);
        Write("costs.csv","ID,Price,Currency\nbuy,,EUR\n");
        var study=IndustrialStudy.Read(ErpImport.Import(m));
        Assert.True(study.Readiness.CanPlan);Assert.False(study.Readiness.CanOptimizeCost);
        Assert.Contains("activities[buy].costs",study.Readiness.MissingForCost);
        Assert.Equal("NeedsData",StudySolver.Solve(study).Status);
        Assert.Equal("VerifiedFeasible",StudySolver.Solve(study,"feasibility").Status);
    }
    [Fact]
    public void KilogramConversionDuplicateAndMissingKeys()
    {
        Input();Write("orders.csv","ID,صنف,Unit,Date,Qty,Min,Penalty,Currency,Note\nO,part,kg,2026-11-02,3,1,60,USD,original\n");
        var m=Manifest([new("part","kg","ea",4,Day,null,"item-specific measured mass")],Currencies);
        var data=StudyWire.Decode<StudyData>(ErpImport.Import(m));
        Assert.Equal(Q.Of(12),data.Orders[0].Quantity);
        string original=File.ReadAllText(PathOf("orders.csv"));
        File.AppendAllText(PathOf("orders.csv"),original.Split('\n')[1]+"\n");
        Assert.Throws<StudyException>(()=>ErpImport.Import(m));
        Write("orders.csv",original.Replace("\nO,","\n,"));
        Assert.Throws<StudyException>(()=>ErpImport.Import(m));
    }
    [Fact]
    public void ScenarioLineageAndCashPenaltyAreIndependent()
    {
        var source=IndustrialStudy.Read(StudyWire.ReadFile(Path.Combine(IndustrialPlanningTests.Samples,"factory.json")));
        var patch=StudyWire.Decode<ScenarioPatch>(StudyWire.ReadFile(Path.Combine(IndustrialPlanningTests.Samples,"scenarios","machine-down.json")));
        var raw=StudyScenarios.Apply(source,patch);
        var data=StudyWire.Decode<StudyData>(raw);
        Assert.Equal(source.SourceSha256,data.ScenarioOrigin!.BaseSha256);
        var study=IndustrialStudy.Read(raw);var r=StudySolver.Solve(study);
        var report=StudyReport.Build(study,r.Evidence!);
        Assert.Equal(Q.Of(399),report.Verdict.ShortfallPenalty);
        Assert.Equal(report.Verdict.Objective,report.Verdict.CashSpend+report.Verdict.ShortfallPenalty);
        Assert.Equal(Q.Of(13),report.Orders!.Single(x=>x.Id=="standard").Delivered);
        Assert.Contains(report.Activities!,a=>a.Kind=="transfer");
        var combined=StudyWire.Decode<ScenarioPatch>(StudyWire.ReadFile(Path.Combine(IndustrialPlanningTests.Samples,"scenarios","combined-outage.json")));
        var unavailable=IndustrialStudy.Read(StudyScenarios.Apply(source,combined));var bad=StudySolver.Solve(unavailable);
        var no=StudyReport.Build(unavailable,bad.Evidence!);
        Assert.Equal("ProvenInfeasible",no.Verdict.Status);Assert.Equal(Q.Of(13),no.Verdict.ContradictionMargin);
        Assert.Null(no.Activities);Assert.Null(no.Verdict.CashSpend);
    }
    private static string Key(string output)
    {
        using var json=JsonDocument.Parse(output.Trim());
        using var detail=JsonDocument.Parse(json.RootElement.GetProperty("payload").GetProperty("fields").GetProperty("details").GetString()!);
        return detail.RootElement.GetProperty("key").GetProperty("evidenceId").GetString()!;
    }
    [Fact]
    public async Task IndustrialS10ReopensExactErpAndRejectsSourceAndScopeTampering()
    {
        Input();string m=Manifest(Units,Currencies),proof=PathOf("proof.json"),db=PathOf("evidence.sqlite");
        Assert.Equal(0,(await Run("study","solve-erp",m,"--evidence",proof)).Code);
        var archive=await Run("study","archive",m,"--erp","--evidence",proof,"--database",db,"--tenant","tenant","--run-id","run1","--format","json");
        Assert.True(archive.Code==0,archive.Text);string id=Key(archive.Text);
        var retry=await Run("study","archive",m,"--erp","--evidence",proof,"--database",db,"--tenant","tenant","--run-id","run1","--format","json");
        Assert.Equal(id,Key(retry.Text));
        string restored=PathOf("restored.sqlite");File.Copy(db,restored);
        async Task<(int Code,string Text)> Replay(string tenant="tenant")=>await Run("study","replay",m,"--erp","--database",restored,"--tenant",tenant,"--run-id","run1","--evidence-id",id,"--format","json");
        var replay=await Replay();Assert.True(replay.Code==0,replay.Text);Assert.Equal(id,Key(replay.Text));
        Assert.Equal(4,(await Replay("another")).Code);
        string original=File.ReadAllText(PathOf("orders.csv"));Write("orders.csv",original.Replace("original","changed"));
        Assert.Equal(4,(await Replay()).Code);Write("orders.csv",original);
        using(var connection=new Microsoft.Data.Sqlite.SqliteConnection("Data Source="+restored+";Pooling=False"))
        {
            connection.Open();using var cmd=connection.CreateCommand();
            cmd.CommandText="UPDATE industrial_evidence SET assessment=x'01'";
            Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(()=>cmd.ExecuteNonQuery());
            cmd.CommandText="DROP TRIGGER industrial_evidence_no_update; UPDATE industrial_evidence SET assessment=x'01'";
            cmd.ExecuteNonQuery();
        }
        Assert.Equal(4,(await Replay()).Code);
        // Normalized ERP bytes alone are not accepted by the archive CLI as original ERP.
        File.WriteAllBytes(PathOf("normalized.json"),ErpImport.Import(m));
        Assert.Equal(4,(await Run("study","archive",PathOf("normalized.json"),"--evidence",proof,"--database",db,"--tenant","tenant","--run-id","other")).Code);
    }
    [Fact]
    public async Task ScenarioArchiveRequiresReconstructionAndProvesInfeasibility()
    {
        string baseline=Path.Combine(IndustrialPlanningTests.Samples,"factory.json");
        string patch=Path.Combine(IndustrialPlanningTests.Samples,"scenarios","combined-outage.json");
        string derived=PathOf("derived.json"),proof=PathOf("proof.json"),db=PathOf("scenario.sqlite");
        Assert.Equal(0,(await Run("study","scenario",baseline,"--changes",patch,"--output",derived)).Code);
        Assert.Equal(0,(await Run("study","solve",derived,"--evidence",proof)).Code);
        Assert.Equal(4,(await Run("study","archive",derived,"--evidence",proof,"--database",db,"--tenant","demo","--run-id","s")).Code);
        var archive=await Run("study","archive",derived,"--baseline",baseline,"--patch",patch,"--evidence",proof,"--database",db,"--tenant","demo","--run-id","s","--format","json");
        Assert.True(archive.Code==0,archive.Text);Assert.Contains("ProvenInfeasible",archive.Text);string id=Key(archive.Text);
        var replay=await Run("study","replay",derived,"--baseline",baseline,"--patch",patch,"--database",db,"--tenant","demo","--run-id","s","--evidence-id",id,"--format","json");
        Assert.True(replay.Code==0,replay.Text);Assert.Equal(id,Key(replay.Text));
        Assert.Equal(4,(await Run("study","replay",derived,"--baseline",baseline,"--patch",Path.Combine(IndustrialPlanningTests.Samples,"scenarios","new-line.json"),"--database",db,"--tenant","demo","--run-id","s","--evidence-id",id)).Code);
    }
    public void Dispose()=>dir.Delete(true);
}
