using System.Text.Json;
using System.Text.Json.Serialization;
namespace WowDi.Uadie.Factory.Verification;
public sealed record FactoryWorkerReply(string Status,string? Diagnostic,byte[]? Proof,FactoryVerificationResult? Verification,string? RevisionMode=null,int? ReusedProducts=null,int? ReoptimizedProducts=null);
public static class FactoryWire
{
    public static JsonSerializerOptions Options {get;}=new(){PropertyNamingPolicy=JsonNamingPolicy.CamelCase,
        AllowDuplicateProperties=false,RespectNullableAnnotations=true,RespectRequiredConstructorParameters=true,
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,MaxDepth=24};
    public static byte[] ReadBounded(string path,int maximum)
    {
        using var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        using var m=new MemoryStream();var b=new byte[8192];
        while(true){int n=f.Read(b);if(n==0)return m.ToArray();if(m.Length+n>maximum)throw new WowDi.Contracts.ContractException("factory.size","Input exceeds byte budget.");m.Write(b,0,n);}
    }
}
