using IndustrialGeneralMath;
using WowDi.Research.Sparse;
namespace AdvancedResearch.Dominance;

// Each finite side is implied by a retained original row. No new rows or altered bounds.
internal sealed record SideWitness(int Retained,Q Scale);
internal sealed record DominanceWitness(int Removed,SideWitness? Lower,SideWitness? Upper);
internal static class DominanceProof
{
    internal const int MaxRows=100_000,MaxVariables=100_000,MaxTermsPerRow=4096,MaxNonzeros=1_000_000;
    internal static bool Admitted(LinearModel m,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if(m.Rows.Length>MaxRows||m.Variables.Length>MaxVariables)return false;
        var ids=new HashSet<string>(StringComparer.Ordinal);
        foreach(var v in m.Variables)
        {
            ct.ThrowIfCancellationRequested();
            if(string.IsNullOrEmpty(v.Name)||!ids.Add(v.Name)||v.Lower is {} l&&v.Upper is {} u&&l>u)return false;
        }
        ids.Clear();long count=0;
        foreach(var r in m.Rows)
        {
            ct.ThrowIfCancellationRequested();
            if(string.IsNullOrEmpty(r.Name)||!ids.Add(r.Name)||r.Terms.Length>MaxTermsPerRow||r.Lower is {} l&&r.Upper is {} u&&l>u)return false;
            count+=r.Terms.Length;if(count>MaxNonzeros)return false;
            int prev=-1;
            foreach(var (j,a) in r.Terms){if(j<=prev||j>=m.Variables.Length||a.Sign==0)return false;prev=j;}
        }
        return true;
    }
    // Compare a with b*k without constructing a bounded Q intermediate.
    private static int CompareScaled(Q a,Q b,Q k)=>(a.N*b.D*k.D).CompareTo(b.N*k.N*a.D);
    private static bool CheckSide(LinearModel m,int removed,SideWitness w,bool lower,HashSet<int> removals,CancellationToken ct)
    {
        if(w.Retained<0||w.Retained>=m.Rows.Length||removals.Contains(w.Retained)||w.Scale.Sign==0)return false;
        var a=m.Rows[removed];var b=m.Rows[w.Retained];
        if(a.Terms.Length==0||a.Terms.Length!=b.Terms.Length)return false;
        for(int i=0;i<a.Terms.Length;i++)
        {
            ct.ThrowIfCancellationRequested();
            if(a.Terms[i].Column!=b.Terms[i].Column||CompareScaled(a.Terms[i].Value,b.Terms[i].Value,w.Scale)!=0)return false;
        }
        var implied=(lower==(w.Scale.Sign>0))?b.Lower:b.Upper;
        var original=lower?a.Lower:a.Upper;
        if(implied is not {} v||original is not {} o)return false;
        int cmp=CompareScaled(o,v,w.Scale);
        return lower?cmp<=0:cmp>=0;
    }
    internal static bool Verify(LinearModel m,DominanceWitness[] plan,CancellationToken ct)
    {
        if(!Admitted(m,ct)||plan.Length>m.Rows.Length)return false;
        var removals=new HashSet<int>();long work=0;
        foreach(var w in plan)
        {
            ct.ThrowIfCancellationRequested();
            if(w.Removed<0||w.Removed>=m.Rows.Length||!removals.Add(w.Removed))return false;
        }
        foreach(var w in plan)
        {
            ct.ThrowIfCancellationRequested();
            var row=m.Rows[w.Removed];
            // Empty support never removed in this profile, even if vacuous.
            if(row.Terms.Length==0)return false;
            if((row.Lower is null)!=(w.Lower is null)||(row.Upper is null)!=(w.Upper is null))return false;
            work+=(long)row.Terms.Length*((w.Lower is null?0:1)+(w.Upper is null?0:1));
            if(work>2L*MaxNonzeros)return false;
            if(w.Lower is {} l&&!CheckSide(m,w.Removed,l,true,removals,ct))return false;
            if(w.Upper is {} u&&!CheckSide(m,w.Removed,u,false,removals,ct))return false;
        }
        return true;
    }
    internal static Q[] LiftDual(LinearModel m,DominanceWitness[] plan,Q[] reduced,CancellationToken ct)
    {
        if(!Verify(m,plan,ct)||reduced.Length!=m.Rows.Length-plan.Length)throw new ArgumentException("invalid lift");
        var removed=plan.Select(w=>w.Removed).ToHashSet();var full=new Q[m.Rows.Length];int j=0;
        for(int i=0;i<full.Length;i++){ct.ThrowIfCancellationRequested();if(!removed.Contains(i))full[i]=reduced[j++];}
        return full;
    }
    internal static LinearModel Apply(LinearModel m,DominanceWitness[] plan,CancellationToken ct)
    {
        if(!Verify(m,plan,ct))throw new ArgumentException("invalid dominance proof");
        var removed=plan.Select(w=>w.Removed).ToHashSet();
        return m with{Rows=m.Rows.Where((_,i)=>!removed.Contains(i)).ToArray()};
    }
}
