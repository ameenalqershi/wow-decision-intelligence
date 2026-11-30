using IndustrialGeneralMath;
using WowDi.Research.Sparse;
namespace AdvancedResearch.Span;
internal sealed record Combination(int Removed,(int Row,Q Weight)[] Terms);
internal sealed record SpanPlan(Combination[] Reductions,Combination? Contradiction=null);
internal static class SpanProof
{
    internal const int MaxRows=100_000,MaxColumns=100_000,MaxNnz=1_000_000,MaxFill=1_000_000,MaxWitness=4096;
    internal const long MaxWork=10_000_000;
    internal static bool Equality(LinearRow r)=>r.Lower is {} l&&r.Upper==l;
    internal static bool Admitted(LinearModel m,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if(m.Rows.Length>MaxRows||m.Variables.Length>MaxColumns)return false;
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
            if(string.IsNullOrEmpty(r.Name)||!ids.Add(r.Name)||r.Lower is {} l&&r.Upper is {} u&&l>u)return false;
            count+=r.Terms.Length;if(count>MaxNnz)return false;
            int prev=-1;
            foreach(var (j,a) in r.Terms){ct.ThrowIfCancellationRequested();if(j<=prev||j>=m.Variables.Length||a.Sign==0)return false;prev=j;}
        }
        return true;
    }
    private static bool Check(LinearModel m,Combination c,HashSet<int> removed,bool contradiction,ref long work,CancellationToken ct)
    {
        if(c.Removed<0||c.Removed>=m.Rows.Length||c.Terms.Length>MaxWitness)return false;
        var target=m.Rows[c.Removed];if(!Equality(target))return false;
        var sum=new Dictionary<int,Q>();Q rhs=0;int prev=-1;
        foreach(var (i,w) in c.Terms)
        {
            ct.ThrowIfCancellationRequested();
            if(++work>MaxWork||i<=prev||i<0||i>=m.Rows.Length||i==c.Removed||removed.Contains(i)||w.Sign==0)return false;
            var r=m.Rows[i];if(!Equality(r))return false;prev=i;
            rhs+=w*r.Lower!.Value;
            foreach(var (j,a) in r.Terms)
            {
                ct.ThrowIfCancellationRequested();
                if(++work>MaxWork)return false;
                Q value=sum.GetValueOrDefault(j)+w*a;
                if(value==0)sum.Remove(j);else sum[j]=value;
                if(sum.Count>MaxFill)return false;
            }
        }
        if(sum.Count!=target.Terms.Length)return false;
        foreach(var (j,a) in target.Terms){ct.ThrowIfCancellationRequested();if(++work>MaxWork||!sum.TryGetValue(j,out var v)||a!=v)return false;}
        return contradiction?rhs!=target.Lower!.Value:rhs==target.Lower!.Value;
    }
    internal static bool Verify(LinearModel m,SpanPlan p,CancellationToken ct)
    {
        if(!Admitted(m,ct)||p.Reductions.Length>m.Rows.Length)return false;
        var removed=new HashSet<int>();long work=0;
        foreach(var w in p.Reductions){ct.ThrowIfCancellationRequested();if(!removed.Add(w.Removed))return false;}
        try
        {
            foreach(var w in p.Reductions)if(!Check(m,w,removed,false,ref work,ct))return false;
            if(p.Contradiction is {} c&&(removed.Contains(c.Removed)||!Check(m,c,removed,true,ref work,ct)))return false;
            return true;
        }
        catch(OverflowException){return false;}
    }
    internal static LinearModel Apply(LinearModel m,SpanPlan p,CancellationToken ct)
    {
        if(!Verify(m,p,ct)||p.Contradiction is not null)throw new ArgumentException("invalid or infeasible plan");
        var removed=p.Reductions.Select(w=>w.Removed).ToHashSet();
        return m with{Rows=m.Rows.Where((_,i)=>!removed.Contains(i)).ToArray()};
    }
    internal static Q[] LiftDual(LinearModel m,SpanPlan p,Q[] y,CancellationToken ct)
    {
        if(!Verify(m,p,ct)||p.Contradiction is not null||y.Length!=m.Rows.Length-p.Reductions.Length)throw new ArgumentException("invalid lift");
        var removed=p.Reductions.Select(w=>w.Removed).ToHashSet();var full=new Q[m.Rows.Length];int k=0;
        for(int i=0;i<full.Length;i++){ct.ThrowIfCancellationRequested();if(!removed.Contains(i))full[i]=y[k++];}
        return full;
    }
}
