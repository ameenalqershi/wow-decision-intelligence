using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using IndustrialGeneralMath;
using WowDi.Research.Sparse;

[assembly: InternalsVisibleTo("WowDi.Uadie.Industrial")]

namespace WowDi.IndustrialPlanning;

public sealed record Order(string Id, string Item, string Unit, DateOnly Day, Q Quantity,
    string Site = "default", Q? MinimumDelivery = null, Q? ShortfallPenalty = null, Q? RevenuePerUnit = null,string? Lot=null,string[]? EligibleLots=null,Q? FefoPriority=null);
public sealed record MaterialLot(string Id,string Item,string Unit,DateOnly AvailableFrom,DateOnly ExpiresOn,string? QualityStatus=null);
public sealed record FefoScoring(string Source, Dictionary<string,Q> UnitWeights);
public sealed record Flow(string Item, string Unit, DateOnly Day, Q Amount, string Site = "default",string? Lot=null);
public sealed record Capacity(string Resource, string Unit, DateOnly Day, Q Limit);
public sealed record Use(string Resource, string Unit, DateOnly Day, Q Amount);
public sealed record Activity(string Id, string Kind, DateOnly Day, Q Maximum, Flow[] Flows,
    Q Minimum = default, bool Integer = false, Use[]? Uses = null, Dictionary<string,Q>? Costs = null);
public sealed record Budget(string Id, string[] Categories, Q Limit, DateOnly? From = null, DateOnly? Through = null)
{
    internal bool Covers(DateOnly day) => (From is null || day >= From) && (Through is null || day <= Through);
}
public sealed record ImpactMetric(string Id,string Unit,string Source,Dictionary<string,Q> Rates,Q? Limit=null);
public sealed record ProductionPlan(Activity[] Activities, Capacity[]? Capacities = null, Budget[]? Budgets = null,ImpactMetric[]? Metrics=null,bool? LinkedCapacityProof=null,bool? ReduceLinkedCapacity=null);
public sealed record ErpFileIdentity(string Path, string Sha256, long Bytes);
public sealed record UnitConversion(string Item,string FromUnit,string ToUnit,Q Factor,DateOnly EffectiveFrom,[property:JsonIgnore(Condition=JsonIgnoreCondition.Never)] DateOnly? EffectiveThrough,string Source);
public sealed record CurrencyConversion(string FromCurrency,string ToCurrency,Q Factor,DateOnly EffectiveFrom,[property:JsonIgnore(Condition=JsonIgnoreCondition.Never)] DateOnly? EffectiveThrough,string Source);
public sealed record ErpCellSource(string File, long Record, string? Sheet = null, string? Column = null);
public sealed record ErpRateSource(string Table, string Owner, ErpCellSource Cell, DateOnly EffectiveFrom, string Source,
    string? Activity = null, DateOnly? EffectiveThrough = null);
public sealed record ErpOrigin(string Importer, string ManifestSha256, ErpFileIdentity[] Files,
    UnitConversion[]? UnitConversions=null,CurrencyConversion[]? CurrencyConversions=null,ErpRateSource[]? RateSources=null);
public sealed record ScenarioOrigin(string BaseSha256, string PatchSemanticSha256);
public sealed record StudyData(string Schema, string TenantId, string ModelId, string RevisionId,
    Order[] Orders, string? Currency = null, ProductionPlan? Planning = null, ErpOrigin? ErpOrigin = null, ScenarioOrigin? ScenarioOrigin = null, MaterialLot[]? Lots=null,bool? TraceLots=null,FefoScoring? FefoScoring=null);

public sealed class StudyException(string message) : Exception(message);

public static class StudyWire
{
    public const string Version = "wowdi.industrial-planning/1";
    public const int MaximumBytes = 128 * 1024 * 1024;
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.General)
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false, RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true, MaxDepth = 32,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new QuantityConverter() }
    };

    public static byte[] ReadFile(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        long size = stream.Length;
        if (size > MaximumBytes) throw new StudyException("File exceeds 128 MiB.");
        var bytes = new byte[(int)size];
        stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1) throw new StudyException("File changed while reading.");
        return bytes;
    }

    public static T Decode<T>(byte[] bytes) where T : class
    {
        if (bytes.Length > MaximumBytes) throw new StudyException("File exceeds 128 MiB.");
        return JsonSerializer.Deserialize<T>(bytes, Json) ?? throw new StudyException("Expected a JSON object.");
    }

    public static byte[] Encode<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value, Json);
    public static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    public static Q Number(string value)
    {
        try { return ExactToken.Parse(value, true); }
        catch (Exception ex) when (ex is FormatException or OverflowException or DivideByZeroException)
        { throw new StudyException("Invalid exact quantity or arithmetic limit."); }
    }

    public static void SaveNew(string path, byte[] bytes, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (bytes.Length > MaximumBytes) throw new StudyException("Output exceeds 128 MiB.");
        var full = Path.GetFullPath(path);
        var temp = full + ".tmp-" + Guid.NewGuid().ToString("N");
        bool ownsTemp = false;
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            token.ThrowIfCancellationRequested();
            using (var stream = new FileStream(temp, options))
            {
                ownsTemp = true;
                const int chunkSize = 64 * 1024;
                for (int offset = 0; offset < bytes.Length; offset += chunkSize)
                {
                    token.ThrowIfCancellationRequested();
                    stream.Write(bytes.AsSpan(offset, Math.Min(chunkSize, bytes.Length - offset)));
                }
                token.ThrowIfCancellationRequested();
                stream.Flush(true);
            }
            token.ThrowIfCancellationRequested();
            // Publication is the commit point; never overwrite existing evidence.
            File.Move(temp, full, overwrite: false);
            ownsTemp = false;
        }
        finally { if (ownsTemp) File.Delete(temp); }
    }

    private sealed class QuantityConverter : JsonConverter<Q>
    {
        public override Q Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.String) return Number(reader.GetString()!);
            if (reader.TokenType != JsonTokenType.Number) throw new JsonException("Expected a number or exact numeric string.");
            using var element = JsonDocument.ParseValue(ref reader);
            return Number(element.RootElement.GetRawText());
        }
        public override void Write(Utf8JsonWriter writer, Q value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString());
    }
}

internal static class Keys
{
    internal static string Material(string site, string item, string unit, DateOnly day) =>
        $"material|{site}|{item}|{unit}|{day:yyyy-MM-dd}";
    internal static string Material(Flow f) => f.Lot is null?Material(f.Site, f.Item, f.Unit, f.Day):$"lot|{f.Site}|{f.Item}|{f.Unit}|{f.Lot}|{f.Day:yyyy-MM-dd}";
    internal static string Allocation(string order,string lot)=>"allocation|"+order+"|"+lot;
    internal static string OrderRow(string id)=>"delivery|"+id;
    internal static string LotRow(Order o,string lot)=>Material(o with{Lot=lot});
    internal static string Material(Order o) => o.Lot is null?Material(o.Site, o.Item, o.Unit, o.Day):$"lot|{o.Site}|{o.Item}|{o.Unit}|{o.Lot}|{o.Day:yyyy-MM-dd}";
    internal static string Resource(string id, DateOnly day) => $"resource|{id}|{day:yyyy-MM-dd}";
    internal static string Metric(string id) => "metric|" + id;
    internal static string Budget(string id) => "budget|" + id;
    internal static string Activity(string id) => "activity|" + id;
    internal static string Short(string id) => "short|" + id;
}

public sealed record DemandTotal(string Site, string Item, string Unit, Q Quantity);
public sealed record Readiness(bool CanPlan, bool CanOptimizeCost, string[] MissingForPlanning,
    string[] MissingForCost, DemandTotal[] Demand, int Orders, int Activities, int Periods);

public sealed class IndustrialStudy
{
    internal StudyData Data { get; }
    public string TenantId => Data.TenantId;
    public string ModelId => Data.ModelId;
    public string RevisionId => Data.RevisionId;
    public string SourceSha256 { get; }
    public Readiness Readiness { get; }
    private IndustrialStudy(StudyData data, string hash)
    {
        Data = data;
        SourceSha256 = hash;
        Readiness = Admission.Check(data);
    }
    public static IndustrialStudy Read(byte[] bytes) => new(StudyWire.Decode<StudyData>(bytes), StudyWire.Hash(bytes));
}
