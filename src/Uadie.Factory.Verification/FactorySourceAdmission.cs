using System.Text;
using System.Text.Json;
using WowDi.Udir;
namespace WowDi.Uadie.Factory.Verification;

internal sealed record FactorySource(string Profile,string TenantId,string ModelId,string RevisionId,string PeriodOrigin,string ObjectiveOffset,FactoryProduct[] Products,FactoryResources Limits);

public static class FactorySourceAdmission
{
    public const string Profile="wowdi.factory.production-two-period/1";
    public const int MaximumBytes=131072;
    internal static (FactorySource Source,FactoryInput Input,string Digest,int Length) Read(ReadOnlyMemory<byte> raw)
    {
        if(raw.Length is <1 or >MaximumBytes)throw FactoryProfile.Bad("factory.source.size","Source size exceeds the admitted limit.");
        var frozen=raw.ToArray();
        var text=new UTF8Encoding(false,true).GetString(frozen);
        var source=text.TrimStart().StartsWith('{')?(JsonSerializer.Deserialize<FactorySource>(frozen,FactoryProfile.Json)??throw FactoryProfile.Bad("factory.source","Missing source.")):FactoryCsvSource.Read(text);
        if(source.Profile!=Profile)throw FactoryProfile.Bad("factory.source.profile","Unsupported factory source profile.");
        if(!DateTimeOffset.TryParseExact(source.PeriodOrigin,"yyyy-MM-dd'T'00:00:00'Z'",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.AssumeUniversal|System.Globalization.DateTimeStyles.AdjustToUniversal,out var origin)||origin>DateTimeOffset.MaxValue.AddDays(-2))
            throw FactoryProfile.Bad("factory.source.period","Expected a UTC midnight with a representable two-day horizon.");
        var input=new FactoryInput(source.Products,source.Limits);FactoryModel.Admit(input);
        _=FactoryProfile.Number(source.ObjectiveOffset);
        return(source,input,FactoryProfile.Hash(frozen),new UTF8Encoding(false,true).GetCharCount(frozen));
    }
    // Does not use the importer. The original affine graph is independently compared to source fields.
    public static void VerifyMapping(ReadOnlyMemory<byte> sourceBytes,ReadOnlyMemory<byte> udirBytes,CancellationToken ct=default)
    {
        var (s,f,digest,length)=Read(sourceBytes);
        var doc=UdirDocument.Read(udirBytes);var m=doc.Model;
        if(m.TenantId!=s.TenantId||m.ModelId!=s.ModelId||m.RevisionId!=s.RevisionId||m.TimeBasis.Origin!=s.PeriodOrigin||
            m.InputDigests.Length!=1||m.InputDigests[0]!=digest||m.Sources.Length!=1||m.Sources[0]!=new SourceDocument("factory-source",digest,length))
            throw FactoryProfile.Bad("factory.source.identity","Source and UDIR identities or periods differ.");
        OriginalFactoryMath.Check(doc,f,FactoryProfile.Number(s.ObjectiveOffset),ct);
    }
}
