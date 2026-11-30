using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using WowDi.Contracts;
using WowDi.Solver.Contracts;
using WowDi.Udir;
using WowDi.Research.Sparse;
using IndustrialGeneralMath;

[assembly: InternalsVisibleTo("WowDi.Uadie.Factory.Adapter")]
namespace WowDi.Uadie.Factory.Verification;

public sealed record FactoryRunScope(string TenantId,string ModelId,string RevisionId,string RunId,string RawSha256,string CanonicalSha256);
public sealed record FactoryVerificationResult(FactoryRunScope Scope,string EvidenceSha256,string VerifierVersion,string VerifierArtifactSha256,string SemanticSha256,MathematicalStatus Status,
    ImmutableDictionary<string,string>? Incumbent,string? ObjectiveId,string? Objective,string? Bound,string? Unit,int CheckedConstraints);
internal sealed record FactoryProof(string Profile,string VerifierVersion,FactoryRunScope Scope,string SemanticSha256,FactoryInput Input,string Offset,FactoryReceipt Receipt);
public static class FactoryProfile
{
    public const string Id="uadie.factory.two-period/1";
    public const string VerifierVersion="uadie.factory.verify/1";
    public const int MaxProofBytes=131072;
    public static SolverIdentity Identity=>new("uadie-factory","0.1-preview",System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier);
    public static SolverCapabilities Capabilities=>new(Identity,["integer.linear","rational.linear"],[ScalarKind.Integer,ScalarKind.Rational],"1000000000",null,1,false,true,true);
    public static MeasurementSemantics Measurements()=>new([new("day","time","86400"),new("batch","batch","1"),new("item","item","1"),
        new("labor","labor","1"),new("energy","energy","1"),new("material","material","1"),new("cost","cost","1")],[],["factory"]);
    internal static readonly JsonSerializerOptions Json=new(){PropertyNamingPolicy=JsonNamingPolicy.CamelCase,AllowDuplicateProperties=false,
        RespectNullableAnnotations=true,RespectRequiredConstructorParameters=true,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,MaxDepth=16};
    public static string Hash(ReadOnlySpan<byte> bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
    public static string ArtifactSha256()=>Hash(File.ReadAllBytes(typeof(FactoryProfile).Assembly.Location));
    public static FactoryRunScope Scope(ReadOnlyMemory<byte> raw,string run)
    {
        if(string.IsNullOrWhiteSpace(run)||run.Length>96||run.Any(c=>!char.IsAsciiLetterOrDigit(c)&&c is not ('-' or '_')))throw Bad("factory.run","Invalid run identity.");
        var doc=UdirDocument.Read(raw);var m=doc.Model;
        return new(m.TenantId,m.ModelId,m.RevisionId,run,Hash(raw.Span),Hash(doc.Write()));
    }
    internal static ContractException Bad(string code,string message)=>new(code,message);
    internal static Q Number(string s)=>ExactToken.Parse(s,true);
    internal static int Integer(Q q,string field)
    {if(!q.IsInteger||q.N<int.MinValue||q.N>int.MaxValue)throw Bad("factory.integer","Expected exact integer: "+field);return (int)q.N;}
    public static void Admit(UdirDocument doc,CancellationToken ct=default)
    {
        ct.ThrowIfCancellationRequested();var m=doc.Model;
        if(doc.MinorVersion!=0||doc.Extensions is not null||!m.Scenarios.IsEmpty||m.Symbols.Any(s=>s.Role!=SymbolRole.Variable))throw Bad("factory.profile","Extensions, scenarios and external facts are not supported.");
        if(m.TimeBasis.CalendarId!="factory"||m.TimeBasis.TimeZoneId!="UTC"||m.TimeBasis.TickUnit!="day")throw Bad("factory.period","Two consecutive daily periods in the factory UTC calendar are required.");
        if(m.Requires.Any(f=>f is not ("integer.linear" or "rational.linear"))||m.Objectives.Length!=1||m.Constraints.Any(c=>!c.Hard))throw Bad("factory.profile","One hard affine objective without scenarios is required.");
        var goal=m.Objectives[0];
        if(goal.Direction!=Direction.Minimize)throw Bad("factory.direction","Factory preview supports cost minimization only.");
        if(goal.Weight!="1"||goal.Tolerance!="0")throw Bad("factory.objective","Objective weight must be one and tolerance zero.");
        if(m.Symbols.Length is <5 or >80||m.Expressions.Length>5000||m.Constraints.Length>39||m.Types.Length>64)throw Bad("factory.size","Model exceeds the factory preview profile.");
        if(m.Types.Any(t=>t.Kind is not (ScalarKind.Integer or ScalarKind.Rational or ScalarKind.Boolean)||t.Currency is not null))throw Bad("factory.unit","Unsupported scalar domain or currency.");
        doc.ValidateMeasurements(Measurements());
        var types=m.Types.ToDictionary(t=>t.Id,StringComparer.Ordinal);
        var expressions=m.Expressions.ToDictionary(e=>e.Id,StringComparer.Ordinal);
        if(m.Expressions.Any(e=>types[e.TypeId].Kind==ScalarKind.Integer&&e.Op is not (Operation.Symbol or Operation.Literal)))throw Bad("factory.integerExpression","Integer intermediate operations are outside this profile.");
        if(types[expressions[goal.ExpressionId].TypeId] is not {Kind:ScalarKind.Rational,Unit:"cost"})throw Bad("factory.unit","Objective must use the cost unit.");
        foreach(var c in m.Constraints)
        {
            var e=expressions[c.PredicateId];
            if(e.Op is not (Operation.Equal or Operation.LessOrEqual or Operation.GreaterOrEqual))throw Bad("factory.row","Explicit affine comparison required.");
            var unit=c.Id switch{"labor1" or "labor2"=>"labor","energy1" or "energy2"=>"energy","material1" or "material2"=>"material","production_budget"=>"cost",_ when c.Id.EndsWith("_balance1",StringComparison.Ordinal)||c.Id.EndsWith("_balance2",StringComparison.Ordinal)=>"item",_=>throw Bad("factory.row","Unsupported factory constraint identity.")};
            if(types[expressions[e.Arguments[0]].TypeId] is not {Kind:ScalarKind.Rational} t||t.Unit!=unit)throw Bad("factory.unit","Constraint unit does not match its factory resource.");
        }
        foreach(var v in m.Symbols)
        {
            var t=types[v.TypeId];bool batch=v.Id.EndsWith("_batch1",StringComparison.Ordinal)||v.Id.EndsWith("_batch2",StringComparison.Ordinal);
            bool quantity=v.Id.EndsWith("_buy1",StringComparison.Ordinal)||v.Id.EndsWith("_buy2",StringComparison.Ordinal)||v.Id.EndsWith("_stock",StringComparison.Ordinal);
            if(batch?(t.Kind!=ScalarKind.Integer||t.Unit!="batch"):!quantity||t.Kind!=ScalarKind.Rational||t.Unit!="item")
                throw Bad("factory.unit","Variable unit or domain does not match the factory profile.");
            if(v.Lower!="0"||v.Upper is null)throw Bad("factory.domain","Finite nonnegative domains required.");
        }
    }
}
