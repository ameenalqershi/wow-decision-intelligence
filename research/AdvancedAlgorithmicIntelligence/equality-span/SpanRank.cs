using IndustrialGeneralMath;
using AdvancedResearch.Rank;
namespace AdvancedResearch.Span;
internal static class SpanRank
{
    // Scope: rank of the coefficient matrix of equality-only input, not the augmented matrix.
    internal static RankReceipt? Verify(LinearModel m,SpanPlan span,RankWitness minor,CancellationToken ct)
    {
        if(!SpanProof.Verify(m,span,ct)||span.Contradiction is not null||m.Rows.Any(r=>!SpanProof.Equality(r)))return null;
        var a=new SparseMatrix(m.Variables.Length,m.Rows.Select(r=>r.Terms).ToArray());
        var lower=RankVerifier.Verify(a,minor,ct);
        if(lower is null)return null;
        int upper=Math.Min(lower.Upper,m.Rows.Length-span.Reductions.Length);
        if(lower.Lower>upper)return null;
        return new(lower.Lower,upper,lower.Lower==upper);
    }
}
