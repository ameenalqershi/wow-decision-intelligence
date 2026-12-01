using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using WowDi.IndustrialPlanning;
using WowDi.Research.Sparse;
using Xunit;

namespace WowDi.Cli.Tests;

public class IndustrialPlanningTests
{
    internal static readonly string Samples = LocateSamples();
    internal static string LocateSamples()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string path = Path.Combine(dir.FullName,"samples","IndustrialPlanning");
            if (File.Exists(Path.Combine(path,"factory.json"))) return path;
        }
        throw new DirectoryNotFoundException("Industrial planning samples");
    }
    internal static readonly DateOnly Day = new(2026,11,2);
    internal static IndustrialStudy Admit(StudyData data) => IndustrialStudy.Read(StudyWire.Encode(data));
    internal static StudyData Small(Q quantity, ProductionPlan? plan, string? currency = "USD") =>
        new(StudyWire.Version,"t","factory","1",[new("O","part","ea",Day,quantity)],currency,plan);
    internal static Activity Buy(string id,Q max,Q? rate) =>
        new(id,"purchase",Day,max,[new("part","ea",Day,1)],Costs:rate is Q cost ? new() { ["purchase"]=cost } : null);

    [Theory]
    [InlineData("baseline","1615/2","32")]
    [InlineData("machine-down","10723/10","13")]
    [InlineData("supplier-capacity","1843/2","32")]
    [InlineData("raw-price","5047/5","32")]
    [InlineData("demand-surge","2621/2","49")]
    [InlineData("supplier-delay","1010","32")]
    [InlineData("freight-price","1145","32")]
    [InlineData("budget-cut","948","24")]
    [InlineData("short-shift","1174","4")]
    [InlineData("new-line","740","32")]
    [InlineData("redistribute-stock","728","32")]
    public void EachIndustrialChangeHasAnExactPlanAndIndependentEconomicOracle(string scenario,string expected,string service)
    {
        var study = Scenario(scenario);
        var result = StudySolver.Solve(study);
        Assert.Equal("ProvenOptimal",result.Status);
        var replay = StudyVerifier.Verify(study,StudyWire.Decode<StudyEvidence>(StudyWire.Encode(result.Evidence!)));
        Assert.Equal(StudyWire.Number(expected),replay.Objective!.Value);
        Assert.Equal(replay.Objective,replay.LowerBound);
        Assert.Equal(StudyWire.Number(service),replay.Delivered!["standard"]);
        Assert.Equal(Q.Of(48),replay.Delivered["priority"]);
        Assert.Equal(Enumeration(scenario),replay.Objective.Value);
    }

    // This independent oracle uses the fixture's physical recipe and enumerates units pressed
    // on each line and warehouse releases. Procurement and emergency supply have monotone prices.
    private static Q Enumeration(string scenario)
    {
        int best = int.MaxValue;
        int lineA = scenario == "machine-down" ? 39 : 75;
        int lineB = scenario == "new-line" ? 30 : 0;
        int crew = scenario == "short-shift" ? 30 : 90;
        int steelA = scenario switch { "supplier-capacity" => 40, "supplier-delay" => 0, _ => 100 };
        int priceA = scenario == "raw-price" ? 5 : 2;
        int budget = scenario == "budget-cut" ? 160 : 500;
        int freight = scenario == "freight-price" ? 6 : 1;
        int demand = scenario == "demand-surge" ? 108 : 80;
        for (int a = 0; a <= lineA; a++)
        for (int b = 0; b <= lineB && a+b <= crew; b++)
        for (int west = 0; west <= (scenario == "redistribute-stock" ? 8 : 2); west++)
        {
            if (a*2+b*4 > 340 || a+b+west > demand) continue;
            int need = 2*(a+b)-20;
            if (need < 0) continue; // Opening steel must be conserved.
            int primary = priceA < 4 ? Math.Min(need,steelA) : Math.Max(0,need-120);
            int backup = need-primary, raw = primary*priceA+backup*4;
            if (primary > steelA || backup > 120 || raw > budget) continue;
            int emergency = Math.Min(20,demand-a-b-west);
            if (a+b+west+emergency < 48) continue;
            int missed = demand-a-b-west-emergency;
            int twentieths = 20*(raw+12+freight*(a+b)+16*emergency+21*missed)
                + 2*(20+primary) + 90*a + 50*b + 30*west;
            best = Math.Min(best,twentieths);
        }
        return Q.Of(best,20);
    }

    private static IndustrialStudy Scenario(string name)
    {
        var baseStudy = IndustrialStudy.Read(StudyWire.ReadFile(Path.Combine(Samples,"factory.json")));
        if (name == "baseline") return baseStudy;
        var patch = StudyWire.Decode<ScenarioPatch>(StudyWire.ReadFile(Path.Combine(Samples,"scenarios",name+".json")));
        return IndustrialStudy.Read(StudyScenarios.Apply(baseStudy,patch));
    }

    [Fact]
    public void CombinedChangesProveInfeasibilityAndInvalidateBaseEvidence()
    {
        var first = Scenario("baseline"); var later = Scenario("combined-outage");
        var result = StudySolver.Solve(later);
        Assert.Equal("ProvenInfeasible",result.Status);
        Assert.Throws<StudyException>(() => StudyVerifier.Verify(first,result.Evidence!));
        Assert.Throws<StudyException>(() => StudyVerifier.Verify(later,result.Evidence! with { Multipliers=[] }));
    }

    [Fact]
    public void DepartmentalTradeoffsSurviveComparison()
    {
        var first=Scenario("baseline"); var later=Scenario("new-line");
        var diff = StudyComparison.Compare(first,StudySolver.Solve(first).Evidence!,later,StudySolver.Solve(later).Evidence!);
        Assert.Equal(Q.Of(-135,2),diff.ObjectiveDelta!.Value);
        Assert.Equal(Q.Of(33),diff.SpendDelta!["energy"]);
        Assert.Equal(Q.Of(24),diff.SpendDelta["raw"]);
        Assert.Equal(Q.Of(-147,2),diff.SpendDelta["labor"]);
    }

    [Fact]
    public void OptionalDataAndDeclaredZeroCapacityHaveDistinctResults()
    {
        var bare = Admit(Small(1,null,null));
        Assert.Equal(Q.One,bare.Readiness.Demand.Single().Quantity);
        Assert.Equal("NeedsData",StudySolver.Solve(bare,"feasibility").Status);
        var unpriced = Admit(Small(1,new([Buy("vendor",2,null)]),null));
        Assert.Contains("activities[vendor].costs",StudySolver.Solve(unpriced).Missing);
        Assert.Equal("VerifiedFeasible",StudySolver.Solve(unpriced,"feasibility").Status);
        Assert.Null(StudySolver.Solve(unpriced,"feasibility").Result!.SpendByCategory);
        var withBudget = Admit(Small(1,new([Buy("vendor",2,null)],Budgets:[new("cash",["purchase"],9)])));
        Assert.Equal("NeedsData",StudySolver.Solve(withBudget,"feasibility").Status);
        Assert.Equal("ProvenInfeasible",StudySolver.Solve(Admit(Small(1,new([])))).Status);
    }

    [Fact]
    public void MixedIntegerOptimumIsNotPromotedAboveItsVerifiedBound()
    {
        var package = Buy("pack",2,1) with { Integer=true, Flows=[new("part","ea",Day,2)] };
        var unit = Buy("each",3,3);
        var study = Admit(Small(3,new([package,unit])));
        var run = StudySolver.Solve(study,enableBranchProof:false);
        Assert.Equal("CertifiedGap",run.Status);
        Assert.Equal(Q.Of(4),run.Result!.Objective!.Value);
        Assert.Equal(Q.Of(3,2),run.Result.LowerBound!.Value);
        Assert.Throws<StudyException>(() => StudyVerifier.Verify(study,run.Evidence! with
            { Decisions=new() { ["activity|pack"]=Q.Of(3,2) } }));
    }

    [Fact]
    public void SourceRejectsUnitConfusionInvalidMovementAndUnknownFields()
    {
        var bad = Buy("P",3,0) with { Flows=[new("part","kg",Day,1)] };
        Assert.Throws<StudyException>(() => Admit(Small(1,new([bad]))));
        var transfer = bad with { Kind="transfer", Flows=[new("part","ea",Day,-1,"A"),new("part","ea",Day,2,"B")] };
        Assert.Throws<StudyException>(() => Admit(Small(1,new([transfer]))));
        var bytes=StudyWire.Encode(Small(1,null));
        var json = JsonNode.Parse(bytes)!.AsObject(); json.Add("unknown",42);
        Assert.Throws<JsonException>(() => IndustrialStudy.Read(Encoding.UTF8.GetBytes(json.ToJsonString())));
        var dup = Encoding.UTF8.GetString(bytes).Replace("\"tenantId\":","\"tenantId\":\"other\",\"tenantId\":",StringComparison.Ordinal);
        Assert.Throws<JsonException>(() => IndustrialStudy.Read(Encoding.UTF8.GetBytes(dup)));
    }

    [Fact]
    public void OriginalMaterialAndResourceEquationsRejectForgedEvidence()
    {
        var study = Scenario("baseline"); var witness = StudySolver.Solve(study).Evidence!;
        var altered = new Dictionary<string,Q>(witness.Decisions) { ["activity|press-a"]=76 };
        Assert.Throws<StudyException>(() => StudyVerifier.Verify(study,witness with { Decisions=altered }));
        var prices = new Dictionary<string,Q>(witness.Multipliers) { ["resource|mill-a|2026-11-05"]=1 };
        Assert.Throws<StudyException>(() => StudyVerifier.Verify(study,witness with { Multipliers=prices }));
    }
}
