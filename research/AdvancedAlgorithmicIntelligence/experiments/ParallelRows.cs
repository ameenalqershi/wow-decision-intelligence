using System.Numerics;
using System.Text;
using IndustrialGeneralMath;
using WowDi.Research.Sparse;

namespace AdvancedResearch;

// A plan over the immutable-by-convention original sparse model; not a published certificate.
internal sealed record RowWitness(int Removed, int Retained, Q Scale);
internal static class ParallelRows
{
    internal static RowWitness[] Discover(LinearModel m, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (m.Rows.Length > 100_000 || m.Variables.Length > 100_000) return [];
        var representatives = new Dictionary<string,int>(StringComparer.Ordinal);
        var plan = new List<RowWitness>();
        long nnz = 0, keyChars = 0;
        for (int i = 0; i < m.Rows.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            var r = m.Rows[i];
            nnz += r.Terms.Length;
            if (nnz > 1_000_000) return [];
            if (r.Terms.Length is 0 or > 4096 || !RowProof.ValidRow(r,m.Variables.Length)) continue;
            try
            {
                var pivot = r.Terms[0].Value;
                var sb = new StringBuilder();
                foreach (var (column,value) in r.Terms)
                {
                    ct.ThrowIfCancellationRequested();
                    sb.Append(column).Append(':').Append(value/pivot).Append(';');
                    if (sb.Length > 65_536) break;
                }
                if (sb.Length > 65_536) continue;
                var lo = pivot.Sign > 0 ? r.Lower : r.Upper;
                var hi = pivot.Sign > 0 ? r.Upper : r.Lower;
                sb.Append('|').Append(lo is {} l ? (l/pivot).ToString() : "*");
                sb.Append('|').Append(hi is {} u ? (u/pivot).ToString() : "*");
                if (sb.Length > 65_536) continue;
                var key = sb.ToString();
                if (representatives.TryGetValue(key,out var j))
                {
                    var witness = new RowWitness(i,j,pivot/m.Rows[j].Terms[0].Value);
                    if (RowProof.CheckPair(m,witness,ct)) plan.Add(witness);
                }
                else
                {
                    keyChars += key.Length;
                    if (keyChars > 16_000_000) return [];
                    representatives.Add(key,i);
                }
            }
            catch (OverflowException) { /* decline reduction, preserve row */ }
        }
        return plan.ToArray();
    }
}

// No normalized keys or producer logic. Direct exact integer products avoid bounded Q multiplication.
internal static class RowProof
{
    internal static bool ValidRow(LinearRow r,int variables)
    {
        if (r.Lower is {} lo && r.Upper is {} hi && lo>hi) return false;
        int prev=-1;
        foreach(var (j,a) in r.Terms)
        {
            if(j<=prev || j>=variables || a.Sign==0) return false;
            prev=j;
        }
        return true;
    }
    private static bool Scaled(Q a,Q b,Q k) =>
        a.N*b.D*k.D == b.N*k.N*a.D;
    private static bool Side(Q? a,Q? b,Q k) =>
        a is {} x ? b is {} y && Scaled(x,y,k) : b is null;
    internal static bool CheckPair(LinearModel m, RowWitness w,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if(w.Removed<=w.Retained || w.Retained<0 || w.Removed>=m.Rows.Length || w.Scale.Sign==0) return false;
        var a=m.Rows[w.Removed];var b=m.Rows[w.Retained];
        if(a.Terms.Length==0 || a.Terms.Length>4096 || a.Terms.Length!=b.Terms.Length ||
            !ValidRow(a,m.Variables.Length)||!ValidRow(b,m.Variables.Length)) return false;
        for(int i=0;i<a.Terms.Length;i++)
        {
            ct.ThrowIfCancellationRequested();
            if(a.Terms[i].Column!=b.Terms[i].Column || !Scaled(a.Terms[i].Value,b.Terms[i].Value,w.Scale)) return false;
        }
        return w.Scale.Sign>0
            ? Side(a.Lower,b.Lower,w.Scale)&&Side(a.Upper,b.Upper,w.Scale)
            : Side(a.Lower,b.Upper,w.Scale)&&Side(a.Upper,b.Lower,w.Scale);
    }
    internal static bool Verify(LinearModel m,RowWitness[] plan,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if(m.Rows.Length>100_000 || m.Variables.Length>100_000 || plan.Length>m.Rows.Length) return false;
        var removed=new HashSet<int>();
        long terms=0;
        foreach(var w in plan)
        {
            ct.ThrowIfCancellationRequested();
            if(!CheckPair(m,w,ct)||!removed.Add(w.Removed)) return false;
            terms+=m.Rows[w.Removed].Terms.Length;
            if(terms>1_000_000) return false;
        }
        return plan.All(w=>!removed.Contains(w.Retained));
    }
    internal static LinearModel Apply(LinearModel m,RowWitness[] plan,CancellationToken ct)
    {
        if(!Verify(m,plan,ct)) throw new ArgumentException("invalid row plan");
        var removed=plan.Select(x=>x.Removed).ToHashSet();
        return m with { Rows=m.Rows.Where((_,i)=>!removed.Contains(i)).ToArray() };
    }
}
