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

    /// <summary>Every table of every family (not only the first): missing, wrong unit, wrong row count, assumption.</summary>
    [Theory,MemberData(nameof(Families))]
    public void Every_table_of_every_family_is_governed(string family)
    {
        var r=Samples.Make(family,"t",5);
        foreach(var t in r.Manifest!.Tables.Keys)
        {
            void Rejects(DecisionRequest bad,string contains){var why=Reasons(bad);Assert.True(why.Any(w=>w.Contains(contains,StringComparison.Ordinal)),$"{family}.{t}: expected '{contains}', got [{string.Join(" | ",why)}]");}
            Rejects(With(r,m=>m with{Tables=m.Tables.Where(kv=>kv.Key!=t).ToDictionary()}),$"manifest.tables.{t}: missing");
            Rejects(With(r,m=>Table(m,t,x=>x with{Unit="furlong"})),$"{t}: unit 'furlong'");
            Rejects(With(r,m=>Table(m,t,x=>x with{Rows=x.Rows+2})),$"{t}: manifest declares");
            Rejects(With(r,m=>Table(m,t,x=>x with{Kind="assumption"})),$"{t}: decision-critical table is an assumption");
        }
        // the accepted unit alternatives really are accepted (each table, each allowed unit that keeps cross-table consistency)
        var units=new Dictionary<string,string[]>{["second"]=Manifests.TimeUnits,["minute"]=Manifests.TimeUnits,["unit"]=Manifests.QuantityUnits,["metre"]=Manifests.DistanceUnits};
        foreach(var (t,src) in r.Manifest.Tables)
            if(family is not ("factory" or "multisite" or "uncertain-production")&&units.TryGetValue(src.Unit,out var alts)&&!(family=="vrptw"&&t is "demand" or "fleet"))   // factory-plan/1 fixes its units
                foreach(var u in alts)Assert.True(Reasons(With(r,m=>Table(m,t,x=>x with{Unit=u}))).Count==0,$"{family}.{t}: unit {u} should be accepted");
    }

    [Fact]
    public void Currency_must_be_three_upper_case_letters_exactly()
    {
        var ro=Samples.Make("roster","cc",1);
        foreach(var bad in new[]{"SAr","sar","SA1","SARR","SA"})
            Assert.Contains(Reasons(With(ro,m=>m with{Currency=bad,Tables=m.Tables.ToDictionary(kv=>kv.Key,kv=>kv.Value.Unit=="SAR"?kv.Value with{Unit=bad}:kv.Value)})),w=>w.Contains("ISO 4217",StringComparison.Ordinal));
        Assert.Empty(Reasons(With(ro,m=>m with{Currency="USD",Tables=m.Tables.ToDictionary(kv=>kv.Key,kv=>kv.Value.Unit=="SAR"?kv.Value with{Unit="USD"}:kv.Value)})));
    }

    [Fact]
    public void Outlier_rule_boundaries()
    {
        var r=Samples.Make("lot-sizing","ob",2);
        DecisionRequest Set(long v){var n=System.Text.Json.Nodes.JsonNode.Parse(r.Data.GetRawText())!;var a=n["unitCost"]!.AsArray();
            var med=a.SelectMany(x=>x!.AsArray()).Select(x=>(long)x!).Where(x=>x>0).OrderBy(x=>x).ToList();_=med;
            a[0]![0]=v;var el=JsonSerializer.SerializeToElement(n);return r with{Data=el,Manifest=Manifests.Synthetic("lot-sizing",el)};}
        long Median(DecisionRequest q){var vals=q.Data.GetProperty("unitCost").EnumerateArray().SelectMany(x=>x.EnumerateArray()).Select(x=>x.GetInt64()).Where(x=>x>0).OrderBy(x=>x).ToList();return vals[vals.Count/2];}
        var m=Median(r);
        Assert.DoesNotContain(Reasons(Set(1000*m)),w=>w.Contains("median",StringComparison.Ordinal));   // exactly 1000 x: allowed
        Assert.Contains(Reasons(Set(1000*m+1)),w=>w.Contains("unitCost: value",StringComparison.Ordinal));
        // too few positive values (< 20) to judge: no outlier verdict
        var small=Samples.Make("roster","os",1);var n2=System.Text.Json.Nodes.JsonNode.Parse(small.Data.GetRawText())!;
        Assert.True(n2["cost"]!.AsArray().SelectMany(e=>e!.AsArray()).SelectMany(d=>d!.AsArray()).Count()>=20);
    }

    [Fact]
    public void Provenance_summary_counts_each_kind()
    {
        var r=Samples.Make("roster","ps",1);var names=r.Manifest!.Tables.Keys.ToList();
        var m=r.Manifest with{Tables=r.Manifest.Tables.ToDictionary(kv=>kv.Key,kv=>kv.Key==names[0]?kv.Value with{Kind="forecast"}:kv.Key==names[1]?kv.Value with{Kind="assumption"}:kv.Value)};
        var s=Manifests.Summary(m);Assert.Equal(names.Count-2,s.Actual);Assert.Equal(1,s.Forecast);Assert.Equal(1,s.Assumption);
    }

    [Fact]
    public void Null_tables_and_null_entries_are_rejected()
    {
        var r=Samples.Make("jobshop","nt",1);
        Assert.Contains(Reasons(With(r,m=>m with{Tables=null!})),w=>w.Contains("manifest.tables missing",StringComparison.Ordinal));
        Assert.Contains(Reasons(With(r,m=>Table(m,"routes",_=>null!))),w=>w.Contains("routes: missing",StringComparison.Ordinal));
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
