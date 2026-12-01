using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
internal sealed record FactoryEnvelope(string Profile,string RawSha256,FactoryReceipt Receipt);
internal static class FactoryTransport
{
    internal const int MaxBytes=131072;
    internal const string Profile="uadie.factory.two-period.v1";
    internal static readonly JsonSerializerOptions Options=new()
    {
        PropertyNamingPolicy=JsonNamingPolicy.CamelCase,AllowDuplicateProperties=false,
        RespectNullableAnnotations=true,RespectRequiredConstructorParameters=true,
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,MaxDepth=12
    };
    internal static byte[] Read(string path)
    {
        using var f=File.OpenRead(path);using var m=new MemoryStream();byte[] buffer=new byte[8192];int count;
        while((count=f.Read(buffer))!=0){if(m.Length+count>MaxBytes)throw new NotSupportedException("request size");m.Write(buffer,0,count);}
        if(m.Length==0)throw new JsonException("empty request");return m.ToArray();
    }
    internal static string Hash(byte[] b)=>Convert.ToHexString(SHA256.HashData(b));
    internal static (FactoryInput Input,string Hash) Input(string path)
    {
        byte[] raw=Read(path);
        var f=JsonSerializer.Deserialize<FactoryInput>(raw,Options)??throw new JsonException("null input");
        FactoryModel.Admit(f);return(f,Hash(raw));
    }
    internal static void Verify(string input,string receipt,string expected)
    {
        var (f,h)=Input(input);
        if(expected!=h)throw new InvalidOperationException("trusted source hash");
        var e=JsonSerializer.Deserialize<FactoryEnvelope>(Read(receipt),Options)??throw new JsonException("null receipt");
        if(e.Profile!=Profile||e.RawSha256!=h)throw new InvalidOperationException("envelope source identity");
        FactoryVerifier.Replay(f,e.Receipt);
    }
}
