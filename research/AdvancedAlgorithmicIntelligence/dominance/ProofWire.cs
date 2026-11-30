using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using IndustrialGeneralMath;
using WowDi.Research.Sparse;
namespace AdvancedResearch.Dominance;

internal sealed record WireVariable(string Id,string? Lower,string? Upper,bool Integer,string Cost);
internal sealed record WireTerm(int Column,string Coefficient);
internal sealed record WireRow(string Id,string? Lower,string? Upper,WireTerm[] Terms);
internal sealed record WireModel(string Schema,string Tenant,string Source,string Revision,bool Maximize,string Offset,WireVariable[] Variables,WireRow[] Rows);
internal sealed record WireSide(int Retained,string Scale);
internal sealed record WireWitness(int Removed,WireSide? Lower,WireSide? Upper);
internal sealed record WireCertificate(string Schema,string ModelSha256,WireWitness[] Witnesses);
internal static class ProofWire
{
    private const int MaxBytes=16*1024*1024;
    private static readonly JsonSerializerOptions Options=new(){UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,MaxDepth=16};
    internal static byte[] Encode<T>(T value)=>JsonSerializer.SerializeToUtf8Bytes(value,Options);
    internal static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
    internal static byte[] Read(string path)
    {
        using var f=File.OpenRead(path);
        if(f.Length is <=0 or >MaxBytes)throw new FormatException("file size");
        var bytes=new byte[(int)f.Length];f.ReadExactly(bytes);
        if(f.ReadByte()!=-1)throw new FormatException("file changed");
        return bytes;
    }
    internal static T Decode<T>(byte[] data)
    {
        if(data.Length is 0 or >MaxBytes)throw new FormatException("byte budget");
        var result=JsonSerializer.Deserialize<T>(data,Options)??throw new FormatException("null payload");
        // Exact serialization profile rejects duplicate properties, unknown fields, noncanonical form.
        if(!data.AsSpan().SequenceEqual(Encode(result)))throw new FormatException("noncanonical wire");
        return result;
    }
    private static string Id(string x)=>!string.IsNullOrWhiteSpace(x)&&x.Length<=256?x:throw new FormatException("identity");
    private static Q Num(string x)
    {
        if(string.IsNullOrEmpty(x)||x.Length>2500)throw new FormatException("number");
        var q=Q.Parse(x);if(q.ToString()!=x)throw new FormatException("noncanonical number");return q;
    }
    private static Q? NullableNum(string? x)=>x is null?null:Num(x);
    internal static LinearModel Model(WireModel w)
    {
        if(w.Schema!="aai-model/1")throw new FormatException("model schema");
        _=Id(w.Tenant);_=Id(w.Source);_=Id(w.Revision);
        if(w.Variables.Length>DominanceProof.MaxVariables||w.Rows.Length>DominanceProof.MaxRows)throw new FormatException("model dimensions");
        long nnz=0;foreach(var r in w.Rows){nnz+=r.Terms.Length;if(r.Terms.Length>DominanceProof.MaxTermsPerRow||nnz>DominanceProof.MaxNonzeros)throw new FormatException("nnz");}
        return new(w.Maximize,Num(w.Offset),w.Variables.Select(v=>new Variable(Id(v.Id),NullableNum(v.Lower),NullableNum(v.Upper),v.Integer,Num(v.Cost))).ToArray(),
            w.Rows.Select(r=>new LinearRow(Id(r.Id),NullableNum(r.Lower),NullableNum(r.Upper),r.Terms.Select(t=>(t.Column,Num(t.Coefficient))).ToArray())).ToArray());
    }
    internal static WireModel From(LinearModel m,string tenant,string source,string revision)=>new("aai-model/1",tenant,source,revision,m.Maximize,m.Offset.ToString(),
        m.Variables.Select(v=>new WireVariable(v.Name,v.Lower?.ToString(),v.Upper?.ToString(),v.Integer,v.Cost.ToString())).ToArray(),
        m.Rows.Select(r=>new WireRow(r.Name,r.Lower?.ToString(),r.Upper?.ToString(),r.Terms.Select(t=>new WireTerm(t.Column,t.Value.ToString())).ToArray())).ToArray());
    private static WireSide? FromSide(SideWitness? w)=>w is null?null:new(w.Retained,w.Scale.ToString());
    private static SideWitness? ToSide(WireSide? w)=>w is null?null:new(w.Retained,Num(w.Scale));
    internal static WireCertificate From(string hash,DominanceWitness[] plan)=>new("aai-dominance/1",hash,plan.Select(w=>new WireWitness(w.Removed,FromSide(w.Lower),FromSide(w.Upper))).ToArray());
    internal static DominanceWitness[] Plan(WireCertificate w,string expected)
    {
        if(w.Schema!="aai-dominance/1"||w.ModelSha256!=expected||w.Witnesses.Length>DominanceProof.MaxRows)throw new FormatException("proof identity or budget");
        return w.Witnesses.Select(x=>new DominanceWitness(x.Removed,ToSide(x.Lower),ToSide(x.Upper))).ToArray();
    }
}
