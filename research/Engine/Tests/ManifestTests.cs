using System.Text;
using System.Text.Json;
using WowDi.Research.Engine;
using WowDi.Research.Families;
using Xunit;

namespace WowDi.Research.Engine.Tests;

/// <summary>Data provenance for every family: each request must declare source, version, unit, kind and validity of every
/// table; missing, stale, future-dated, inconsistent, truncated, duplicated, assumption-based or implausible data is
/// rejected with its reason and never repaired or guessed.</summary>
public sealed class ManifestTests
{
    private static readonly StandaloneEngine E=new(Path.Combine(Path.GetTempPath(),"wowdi-manifest-unused"));
    private static List<string> Reasons(DecisionRequest r)
    {
        var res=E.Precheck(JsonSerializer.SerializeToUtf8Bytes(r,Json.Options),out _);
        return res is null?[]:res.InputAccepted?["accepted-but-final:"+res.Verdict]:[..res.Rejections];
    }
    private static DecisionRequest With(DecisionRequest r,Func<DataManifest,DataManifest> f)=>r with{Manifest=f(r.Manifest!)};
    private static DataManifest Table(DataManifest m,string name,Func<TableSource,TableSource> f)=>m with{Tables=m.Tables.ToDictionary(kv=>kv.Key,kv=>kv.Key==name?f(kv.Value):kv.Value)};
    private static string FirstTable(string family)=>Samples.Make(family,"x",1).Manifest!.Tables.Keys.First();

    public static TheoryData<string> Families=>new(Samples.Families);

    [Theory,MemberData(nameof(Families))]
    public void A_complete_consistent_manifest_is_admitted(string family)=>Assert.Empty(Reasons(Samples.Make(family,"ok",3)));

    [Theory,MemberData(nameof(Families))]
    public void Every_rejection_class_is_enforced_for_every_family(string family)
    {
        var r=Samples.Make(family,"m",3);var t=FirstTable(family);
        void Rejects(DecisionRequest bad,string contains){var why=Reasons(bad);Assert.True(why.Any(w=>w.Contains(contains,StringComparison.Ordinal)),$"{family}: expected '{contains}', got [{string.Join(" | ",why)}]");}
        Rejects(r with{Manifest=null},"manifest missing");
        Rejects(With(r,m=>m with{Tables=m.Tables.Where(kv=>kv.Key!=t).ToDictionary()}),"missing (insufficient data");
        Rejects(With(r,m=>Table(m,t,x=>x with{Source=" "})),"source is required");
        Rejects(With(r,m=>Table(m,t,x=>x with{Version=""})),"version is required");
        Rejects(With(r,m=>Table(m,t,x=>x with{Unit="parsec"})),"is not compatible");
        Rejects(With(r,m=>Table(m,t,x=>x with{Kind="rumour"})),"kind must be");
        Rejects(With(r,m=>Table(m,t,x=>x with{Kind="assumption"})),"is an assumption");
        Rejects(With(r,m=>Table(m,t,x=>x with{Rows=x.Rows+1})),"declares");
        Rejects(With(r,m=>Table(m,t,x=>x with{Rows=0})),"declared empty");
        Rejects(With(r,m=>Table(m,t,x=>x with{ValidUntil=m.AsOf.AddSeconds(-1)})),"stale data");
        Rejects(With(r,m=>Table(m,t,x=>x with{RecordedAt=m.AsOf.AddHours(1)})),"information from the future");
        Rejects(With(r,m=>Table(m,t,x=>x with{Kind="forecast",ValidUntil=null})),"forecast must state");
        Rejects(With(r,m=>m with{Tables=new Dictionary<string,TableSource>(m.Tables){["extra"]=m.Tables[t]}}),"unknown table");
        // assumptions are admitted only when the requester allows them explicitly
        Assert.Empty(Reasons(With(r,m=>Table(m,t,x=>x with{Kind="assumption"})) with{Policy=r.Policy with{AllowAssumptions=true}}));
    }

    [Fact]
    public void Currency_rules()
    {
        var ro=Samples.Make("roster","c",1);
        Assert.Contains(Reasons(With(ro,m=>m with{Currency=null})),w=>w.Contains("ISO 4217",StringComparison.Ordinal));
        Assert.Contains(Reasons(With(ro,m=>m with{Currency="SAR/USD"})),w=>w.Contains("ISO 4217",StringComparison.Ordinal));
        Assert.Contains(Reasons(With(ro,m=>Table(m,"costs",x=>x with{Unit="USD"}))),w=>w.Contains("not compatible",StringComparison.Ordinal));   // a table in another currency
        var fs=Samples.Make("flowshop","c",1);
        Assert.Contains(Reasons(With(fs,m=>m with{Currency="SAR"})),w=>w.Contains("without monetary data",StringComparison.Ordinal));
        var fa=Samples.Make("factory","c",1);
        Assert.Contains(Reasons(With(fa,m=>m with{Currency="USD",Tables=m.Tables.ToDictionary(kv=>kv.Key,kv=>kv.Value.Unit=="SAR"?kv.Value with{Unit="USD"}:kv.Value)})),
            w=>w.Contains("contradicts manifest currency",StringComparison.Ordinal));
    }

    [Fact]
    public void Units_must_be_consistent_across_tables()
    {
        var v=Samples.Make("vrptw","u",1);
        Assert.Contains(Reasons(With(v,m=>Table(m,"fleet",x=>x with{Unit="kg"}))),w=>w.Contains("incompatible units",StringComparison.Ordinal));
    }

    [Fact]
    public void Duplicated_fields_are_a_contradiction_not_last_one_wins()
    {
        var json=JsonSerializer.Serialize(Samples.Make("jobshop","d",1),Json.Options);
        var dup=json.Replace("\"jobs\":","\"jobs\": 2, \"jobs\":");
        Assert.NotEqual(json,dup);
        var res=E.Precheck(Encoding.UTF8.GetBytes(dup),out _);
        Assert.NotNull(res);Assert.False(res!.InputAccepted);Assert.Contains("not a valid",res.Rejections[0]);
    }

    [Fact]
    public void Implausible_outliers_are_rejected_unless_explicitly_allowed()
    {
        var r=Samples.Make("lot-sizing","o",2);
        var node=System.Text.Json.Nodes.JsonNode.Parse(r.Data.GetRawText())!;
        node["unitCost"]![0]![0]=50_000_000;   // e.g. a value entered in the wrong currency unit
        var bad=r with{Data=JsonSerializer.SerializeToElement(node)};
        Assert.Contains(Reasons(bad),w=>w.Contains("1000 x the median",StringComparison.Ordinal));
        Assert.DoesNotContain(Reasons(bad with{Policy=bad.Policy with{AllowOutliers=true}}),w=>w.Contains("median",StringComparison.Ordinal));
    }

    [Fact]
    public void Decisions_report_the_kind_of_their_data()
    {
        var dir=Path.Combine(Path.GetTempPath(),"wowdi-man-"+Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var r=Samples.Make("flowshop","k",4,budget:0.5);
            r=With(r,m=>Table(m,"processingTimes",x=>x with{Kind="forecast"}));
            var res=new StandaloneEngine(dir).Decide(JsonSerializer.SerializeToUtf8Bytes(r,Json.Options));
            Assert.True(res.InputAccepted);Assert.Equal(1,res.Provenance!.Forecast);
            Assert.Contains("forecasts/assumptions",res.Recommendation);
        }
        finally{if(Directory.Exists(dir))Directory.Delete(dir,true);}
    }
}
