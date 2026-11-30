using AdvancedResearch.Dominance;
using AdvancedResearch.Rank;
using WowDi.Research.Sparse;
namespace AdvancedResearch.Span;
internal sealed record WireWeight(int Row,string Weight);
internal sealed record WireCombination(int Removed,WireWeight[] Terms);
internal sealed record WireSpan(string Schema,string ModelSha256,WireCombination[] Reductions,WireCombination? Contradiction,RankWitness? Minor);
internal static class SpanWire
{
    private static Q Num(string s)
    {
        if(string.IsNullOrEmpty(s)||s.Length>2500)throw new FormatException("number");
        Q q=Q.Parse(s);if(q.ToString()!=s)throw new FormatException("canonical number");return q;
    }
    private static WireCombination Export(Combination c)=>new(c.Removed,c.Terms.Select(t=>new WireWeight(t.Row,t.Weight.ToString())).ToArray());
    private static Combination Import(WireCombination c)
    {
        if(c.Terms.Length>SpanProof.MaxWitness)throw new FormatException("witness size");
        return new(c.Removed,c.Terms.Select(t=>(t.Row,Num(t.Weight))).ToArray());
    }
    internal static WireSpan From(string hash,SpanPlan plan,RankWitness? minor)=>new("aai-span/1",hash,plan.Reductions.Select(Export).ToArray(),plan.Contradiction is null?null:Export(plan.Contradiction),minor);
    internal static SpanPlan Plan(WireSpan cert,string hash)
    {
        if(cert.Schema!="aai-span/1"||cert.ModelSha256!=hash||cert.Reductions.Length>SpanProof.MaxRows)throw new FormatException("proof identity");
        long terms=0;
        foreach(var c in cert.Reductions){terms+=c.Terms.Length;if(terms>SpanProof.MaxFill)throw new FormatException("total witness budget");}
        return new(cert.Reductions.Select(Import).ToArray(),cert.Contradiction is null?null:Import(cert.Contradiction));
    }
}
