using IndustrialGeneralMath;
using WowDi.Research.Sparse;
namespace WowDi.IndustrialPlanning;

// Exact sparse equality propagation, with original-row dual recovery.
// Only equalities with one remaining column can infer a value.
internal sealed class SingletonElimination
{
    private readonly LinearModel original;
    private readonly (int Row,int Column,Q Coefficient)[] pivots;
    private readonly List<(int Row,Q Coefficient)>[] columns;
    internal FixedColumnReduction Reduction {get;}
    private SingletonElimination(LinearModel original,FixedColumnReduction reduction,
        (int Row,int Column,Q Coefficient)[] pivots,List<(int Row,Q Coefficient)>[] columns)
    {this.original=original;Reduction=reduction;this.pivots=pivots;this.columns=columns;}

    internal static SingletonElimination? Apply(FixedColumnReduction input,CancellationToken ct)
    {
        var m=input.Model;
        if(m.Variables.Length>8192||m.Rows.Length>8192||m.Rows.Sum(r=>(long)r.Terms.Length)>100000)return null;
        var columns=Enumerable.Range(0,m.Variables.Length).Select(_=>new List<(int,Q)>()).ToArray();
        var rows=m.Rows.Select(r=>r.Terms.ToDictionary(t=>t.Column,t=>t.Value)).ToArray();
        var lower=m.Rows.Select(r=>r.Lower).ToArray();var upper=m.Rows.Select(r=>r.Upper).ToArray();
        var ready=new Queue<int>();
        for(int i=0;i<rows.Length;i++)
        {
            ct.ThrowIfCancellationRequested();
            foreach(var (j,a) in rows[i])columns[j].Add((i,a));
            if(rows[i].Count==1&&lower[i] is not null&&lower[i]==upper[i])ready.Enqueue(i);
        }
        var pivots=new List<(int Row,int Column,Q Coefficient)>();
        var fixedValues=new Dictionary<string,Q>(input.Fixed,StringComparer.Ordinal);
        var variables=m.Variables.ToArray();
        while(ready.TryDequeue(out int i)&&pivots.Count<256)
        {
            ct.ThrowIfCancellationRequested();
            if(rows[i].Count!=1||lower[i] is not {} rhs||lower[i]!=upper[i])continue;
            var (j,a)=rows[i].Single();
            var v=variables[j];Q x=rhs/a;
            if(x<v.Lower!.Value||x>v.Upper!.Value||v.Integer&&!x.IsInteger)continue;
            pivots.Add((i,j,a));variables[j]=v with{Lower=x,Upper=x};
            foreach(var (r,b) in columns[j])
            {
                rows[r].Remove(j);lower[r]-=b*x;upper[r]-=b*x;
                if(rows[r].Count==1&&lower[r] is not null&&lower[r]==upper[r])ready.Enqueue(r);
            }
        }
        if(pivots.Count==0)return null;
        // Apply substitution once to the original matrix with the inferred boxes.
        var reduced=FixedColumnReduction.Apply(m with{Variables=variables},ct);
        foreach(var (id,x) in reduced.Fixed)fixedValues.Add(id,x);
        var stats=reduced.Statistics!;
        if(input.Statistics is {} prior)stats=stats with{OriginalVariables=prior.OriginalVariables,OriginalNonzeros=prior.OriginalNonzeros};
        return new(m,new(reduced.Model,fixedValues,stats),pivots.ToArray(),columns);
    }

    internal Q[] Lift(Q[] y,bool exclusion)
    {
        var prices=y.ToArray();
        // Earlier pivot rows contain no later remaining columns, so reverse
        // order cancels each eliminated column's original reduced cost.
        for(int k=pivots.Length-1;k>=0;k--)
        {
            var (i,j,a)=pivots[k];
            Q residual=exclusion?Q.Zero:original.Variables[j].Cost;
            foreach(var (r,b) in columns[j])residual-=prices[r]*b;
            prices[i]+=residual/a;
        }
        return prices;
    }
}
