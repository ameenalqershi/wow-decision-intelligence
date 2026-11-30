using IndustrialGeneralMath;
using WowDi.Research.Sparse;
using AdvancedResearch.Blocks;
namespace AdvancedResearch.Search;
internal sealed record SearchCertificate(BlockPlan Plan,Q[] Multipliers,Q[]? Point);
internal sealed record SearchReceipt(string Status,Q? Bound,Q? Objective);
internal static class SearchProof
{
    internal static SearchReceipt? Verify(LinearModel m,SearchCertificate c,CancellationToken ct)
    {
        // Recompute local minima via prior independent enumerator, not the option catalogue.
        var r=BlockBound.Evaluate(m,c.Plan,c.Multipliers,ct);
        if(r.Bound is not {} b)return null;
        if(c.Point is null)return new("BoundOnly",b,null);
        ct.ThrowIfCancellationRequested();
        var primal=ExactLinear.Check(m,c.Point,null);
        if(primal.Status!=Verdict.VerifiedFeasible||primal.Objective is not {} z||(m.Maximize?z>b:z<b))return null;
        return new(z==b?"ProvenOptimal":"CertifiedGap",b,z);
    }
}
