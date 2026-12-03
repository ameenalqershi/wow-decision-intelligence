using System.Globalization;
using System.Text.Json;

namespace WowDi.Research.Engine;

/// <summary>Provenance of one data table of a request: where it comes from, which version, in which unit, what kind of
/// fact it is (actual / forecast / assumption), when it was recorded and until when it is valid, and how many rows it has
/// (a truncated or padded table no longer matches its declared row count).</summary>
public sealed record TableSource(string Source,string Version,string Unit,string Kind,int Rows,DateTimeOffset? RecordedAt=null,DateTimeOffset? ValidUntil=null);

/// <summary>Request-level data manifest (required for every built-in family). <c>AsOf</c> is the decision time: data
/// recorded after it would be information from the future, data whose validity ended before it is stale.</summary>
public sealed record DataManifest(DateTimeOffset AsOf,string? Currency,IReadOnlyDictionary<string,TableSource> Tables);

public static class Manifests
{
    public static readonly string[] Kinds=["actual","forecast","assumption"];
    public static readonly string[] TimeUnits=["second","minute","hour","day"],QuantityUnits=["unit","kg","tonne","litre","pallet"],DistanceUnits=["metre","km"];
    const string Money="<currency>";

    /// <summary>Per family: table -> (allowed units, decision-critical, row count expected from the data).</summary>
    sealed record Spec(string[] Units,bool Critical,Func<JsonElement,int?> Rows);
    static int? Len(JsonElement d,string p)=>d.ValueKind==JsonValueKind.Object&&d.TryGetProperty(p,out var a)&&a.ValueKind==JsonValueKind.Array?a.GetArrayLength():null;
    static readonly Dictionary<string,Dictionary<string,Spec>> Schemas=new(StringComparer.Ordinal)
    {
        ["flowshop"]=new(){["processingTimes"]=new(TimeUnits,true,d=>Len(d,"p"))},
        ["jobshop"]=new(){["routes"]=new(["index"],true,d=>Len(d,"route")),["durations"]=new(TimeUnits,true,d=>Len(d,"duration"))},
        ["vrptw"]=new(){["locations"]=new(DistanceUnits,true,d=>Len(d,"nodes")),["demand"]=new(QuantityUnits,true,d=>Len(d,"nodes")),
            ["timeWindows"]=new(TimeUnits,true,d=>Len(d,"nodes")),["fleet"]=new(QuantityUnits,true,_=>1)},
        ["lot-sizing"]=new(){["demand"]=new(QuantityUnits,true,d=>Len(d,"demand")),["costs"]=new([Money],true,d=>Len(d,"unitCost")),["resources"]=new(TimeUnits,true,d=>Len(d,"capacity"))},
        ["roster"]=new(){["need"]=new(["person"],true,d=>Len(d,"need")),["costs"]=new([Money],true,d=>Len(d,"cost")),["availability"]=new(["flag"],true,d=>Len(d,"unavailable")),
            ["rules"]=new(["day"],true,_=>1),["shortagePenalty"]=new([Money],true,_=>1)},
        ["flexible-jobshop"]=new(){["operations"]=new(TimeUnits,true,d=>Len(d,"operations")),["orders"]=new(TimeUnits,true,d=>Len(d,"due")),
            ["machines"]=new(["machine"],true,d=>d.ValueKind==JsonValueKind.Object&&d.TryGetProperty("machines",out var m)&&m.TryGetInt32(out var mv)?mv:null)},
        ["multisite"]=new(){["sites"]=new([Money],true,d=>Len(d,"sites")),["warehouses"]=new(["unit"],true,d=>Len(d,"warehouses")),["products"]=new([Money],true,d=>Len(d,"products")),
            ["lanes"]=new([Money],true,d=>Len(d,"lanes")),["demand"]=new(["unit"],true,d=>Len(d,"demand")),["fleet"]=new(["unit"],true,d=>Len(d,"fleet"))},
        ["uncertain-production"]=new(){["products"]=new([Money],true,d=>Len(d,"products")),["capacity"]=new(["hour"],true,_=>1),
            ["scenarios"]=new(["unit"],true,d=>d.ValueKind==JsonValueKind.Object&&d.TryGetProperty("scenarios",out var sc)&&sc.ValueKind==JsonValueKind.Array?Math.Max(1,sc.GetArrayLength()):1)},
        ["factory"]=new(){["demand"]=new(["unit"],true,d=>Len(d,"demand")),["products"]=new([Money],true,d=>Len(d,"products")),["materials"]=new(["unit"],true,d=>Len(d,"materials")),
            ["offers"]=new([Money],true,d=>Len(d,"offers")),["customers"]=new([Money],true,d=>Len(d,"customers")),["capacities"]=new(["hour"],true,d=>Len(d,"regularHours")),
            ["energy"]=new(["kWh"],true,d=>Len(d,"energyPrice"))},
    };

    public static bool Governs(string family)=>Schemas.ContainsKey(family);

    /// <summary>All reasons the manifest does not support a decision (empty = admitted). Never repairs anything.</summary>
    public static List<string> Validate(string family,DataManifest? m,JsonElement data,EnginePolicy pol)
    {
        var e=new List<string>();
        if(!Schemas.TryGetValue(family,out var schema))return e;
        if(family=="factory"&&data.ValueKind==JsonValueKind.Object&&data.TryGetProperty("finance",out var fin)&&fin.ValueKind==JsonValueKind.Object)
            schema=new(schema){["finance"]=new([Money],true,_=>1)};   // liquidity data must be declared like every other table
        if(m is null){e.Add("data manifest missing: the source, version, unit, kind and validity of every table are required (nothing is assumed)");return e;}
        if(m.Tables is null){e.Add("manifest.tables missing");return e;}
        bool money=schema.Values.Any(s=>s.Units.Contains(Money));
        if(money&&!(m.Currency is {Length:3}&&m.Currency.All(char.IsAsciiLetterUpper)))e.Add("manifest.currency must be one ISO 4217 code: this family has monetary data");
        if(!money&&m.Currency is not null)e.Add("manifest.currency given for a family without monetary data (contradiction)");
        foreach(var name in m.Tables.Keys.Where(k=>!schema.ContainsKey(k)))e.Add($"manifest.tables.{name}: unknown table for family {family}");
        foreach(var (name,spec) in schema)
        {
            if(!m.Tables.TryGetValue(name,out var t)||t is null){e.Add($"manifest.tables.{name}: missing (insufficient data for a decision)");continue;}
            if(string.IsNullOrWhiteSpace(t.Source))e.Add($"{name}: source is required");
            if(string.IsNullOrWhiteSpace(t.Version))e.Add($"{name}: version is required");
            if(!Kinds.Contains(t.Kind))e.Add($"{name}: kind must be actual, forecast or assumption (got '{t.Kind}')");
            else if(t.Kind=="assumption"&&spec.Critical&&!pol.AllowAssumptions)e.Add($"{name}: decision-critical table is an assumption; not accepted unless the policy explicitly allows assumptions");
            var units=spec.Units.Select(u=>u==Money?m.Currency??"?":u).ToArray();
            if(!units.Contains(t.Unit,StringComparer.Ordinal))e.Add($"{name}: unit '{t.Unit}' is not compatible (expected {string.Join(" or ",units)})");
            if(t.Rows<=0)e.Add($"{name}: declared empty (insufficient data)");
            else if(spec.Rows(data) is {} n&&n!=t.Rows)e.Add($"{name}: manifest declares {t.Rows} rows but the data has {n} (truncated, padded or mismatched table)");
            if(t.RecordedAt is {} rec&&rec>m.AsOf)e.Add($"{name}: recorded {rec:O} after the decision time {m.AsOf:O} (information from the future)");
            if(t.ValidUntil is {} vu&&vu<m.AsOf)e.Add($"{name}: validity ended {vu:O} before the decision time (stale data)");
            if(t.Kind=="forecast"&&t.ValidUntil is null)e.Add($"{name}: a forecast must state until when it is valid");
        }
        // cross-table unit consistency
        if(family=="vrptw"&&m.Tables.TryGetValue("demand",out var dq)&&m.Tables.TryGetValue("fleet",out var fl)&&dq is not null&&fl is not null&&dq.Unit!=fl.Unit)
            e.Add($"demand is in '{dq.Unit}' but vehicle capacity in '{fl.Unit}' (incompatible units)");
        if(family=="factory"&&data.ValueKind==JsonValueKind.Object&&data.TryGetProperty("currency",out var fc)&&fc.ValueKind==JsonValueKind.String&&fc.GetString()!=m.Currency)
            e.Add($"factory data currency '{fc.GetString()}' contradicts manifest currency '{m.Currency}'");
        e.AddRange(Outliers(family,data,pol));
        return e;
    }

    /// <summary>Implausible values that usually mean a unit or entry error (e.g. halalas typed into a riyal column): a
    /// monetary or quantity value more than 1000 x the median of its positive values. Rejected, never rescaled.</summary>
    static IEnumerable<string> Outliers(string family,JsonElement d,EnginePolicy pol)
    {
        if(pol.AllowOutliers||d.ValueKind!=JsonValueKind.Object)yield break;
        string[] fields=family switch{"lot-sizing"=>["unitCost","setupCost","holding","demand"],"roster"=>["cost"],"vrptw"=>[],_=>[]};
        foreach(var f in fields)
        {
            if(!d.TryGetProperty(f,out var a))continue;
            var vals=new List<long>();Flatten(a,vals);var pos=vals.Where(v=>v>0).OrderBy(v=>v).ToList();
            if(pos.Count<20)continue;
            var med=pos[pos.Count/2];var max=pos[^1];
            if(max>1000*med)yield return $"{f}: value {max} is more than 1000 x the median {med} (possible unit or entry error; correct the data or allow outliers explicitly)";
        }
        static void Flatten(JsonElement x,List<long> acc){if(x.ValueKind==JsonValueKind.Array)foreach(var c in x.EnumerateArray())Flatten(c,acc);else if(x.ValueKind==JsonValueKind.Number&&x.TryGetInt64(out var v))acc.Add(v);}
    }

    public static ProvenanceSummary Summary(DataManifest m)=>new(m.Tables.Values.Count(t=>t.Kind=="actual"),m.Tables.Values.Count(t=>t.Kind=="forecast"),m.Tables.Values.Count(t=>t.Kind=="assumption"));

    /// <summary>A complete, consistent synthetic manifest for test/sample data (everything declared 'actual' from the
    /// synthetic generator; valid for 30 days).</summary>
    public static DataManifest Synthetic(string family,JsonElement data,string source="synthetic generator (no real data)")
    {
        var asOf=new DateTimeOffset(2026,12,1,0,0,0,TimeSpan.Zero);
        var schema=Schemas[family];
        if(family=="factory"&&data.ValueKind==JsonValueKind.Object&&data.TryGetProperty("finance",out var fin)&&fin.ValueKind==JsonValueKind.Object)schema=new(schema){["finance"]=new([Money],true,_=>1)};
        bool money=schema.Values.Any(s=>s.Units.Contains(Money));
        var cur=family=="factory"&&data.TryGetProperty("currency",out var fc)?fc.GetString():money?"SAR":null;
        var tables=schema.ToDictionary(kv=>kv.Key,kv=>new TableSource(source,"v1",kv.Value.Units[0]==Money?cur!:kv.Value.Units[0] switch{"second"=>"minute",var u=>u},
            "actual",kv.Value.Rows(data)??1,asOf.AddDays(-1),asOf.AddDays(30)));
        return new(asOf,cur,tables);
    }
}
