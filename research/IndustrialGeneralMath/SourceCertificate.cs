using System.Text.Json;
using WowDi.Research.Sparse;
namespace IndustrialGeneralMath;
internal static class SourceCertificate
{
    // Expected source/semantic identities are supplied from trusted admission, not the proof.
    internal static Receipt Check(string sourcePath,string expectedSource,string expectedSemantic,string proof)
    {
        try
        {
            if(proof.Length>4_000_000)return new(Verdict.Rejected,Reason:"proof size");
            var source=StrictMps.Read(sourcePath);
            if(source.SourceSha256!=expectedSource||source.SemanticSha256!=expectedSemantic)
                return new(Verdict.Rejected,Reason:"source identity");
            using var doc=JsonDocument.Parse(proof,new JsonDocumentOptions{MaxDepth=8});
            var obj=doc.RootElement;
            if(obj.ValueKind!=JsonValueKind.Object)return new(Verdict.Rejected,Reason:"proof envelope");
            var keys=obj.EnumerateObject().Select(p=>p.Name).ToArray();
            if(keys.Length!=keys.Distinct(StringComparer.Ordinal).Count())return new(Verdict.Rejected,Reason:"duplicate fields");
            string Required(string key)=>obj.GetProperty(key).GetString()??throw new FormatException("null string");
            if(Required("source")!=expectedSource||Required("semantic")!=expectedSemantic)
                return new(Verdict.Rejected,Reason:"proof identity");
            string type=Required("kind");
            bool Has(params string[] names)=>keys.Order(StringComparer.Ordinal).SequenceEqual(names.Order(StringComparer.Ordinal));
            Q[] Read(string key,string[] names)
            {
                var v=obj.GetProperty(key);if(v.ValueKind!=JsonValueKind.Object)throw new FormatException("named vector");
                var dict=new Dictionary<string,Q>(StringComparer.Ordinal);
                foreach(var p in v.EnumerateObject())
                {
                    if(p.Value.ValueKind!=JsonValueKind.String)throw new FormatException("exact number required");
                    var token=p.Value.GetString()!;var q=ExactToken.Parse(token,true);
                    if(token!=q.ToString()||!dict.TryAdd(p.Name,q))throw new FormatException("noncanonical or duplicate vector");
                }
                if(dict.Count!=names.Length||names.Any(n=>!dict.ContainsKey(n)))throw new FormatException("vector identity");
                return names.Select(n=>dict[n]).ToArray();
            }
            var m=source.Model;
            var cn=m.Variables.Select(v=>v.Name).ToArray();var rn=m.Rows.Select(v=>v.Name).ToArray();
            if(type=="optimality"&&Has("source","semantic","kind","primal","dual"))return ExactLinear.Check(m,Read("primal",cn),Read("dual",rn));
            if(type=="feasible"&&Has("source","semantic","kind","primal"))return ExactLinear.Check(m,Read("primal",cn),null);
            if(type=="infeasible"&&Has("source","semantic","kind","dual"))return ExactLinear.Infeasible(m,Read("dual",rn));
            if(type=="unbounded"&&Has("source","semantic","kind","primal","ray"))return ExactLinear.Unbounded(m,Read("primal",cn),Read("ray",cn));
            return new(Verdict.Rejected,Reason:"unsupported proof schema");
        }
        catch(Exception e) when(e is JsonException or FormatException or NotSupportedException or OverflowException or DivideByZeroException or ArgumentException or InvalidOperationException or KeyNotFoundException or IOException)
        {return new(Verdict.Rejected,Reason:"invalid proof or source: "+e.GetType().Name);}
    }
}
