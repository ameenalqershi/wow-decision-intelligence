using IndustrialGeneralMath;
using WowDi.Research.Sparse;
namespace WowDi.IndustrialPlanning;

// Bounded exact row-space discovery. Only original equality rows participate;
// inequalities, original variable boxes and objectives are never discarded.
internal sealed record EqualityRankReduction(LinearModel Model,int Rank,int[] Redundant,Q[]? Contradiction)
{
    internal static EqualityRankReduction? Analyze(LinearModel m,CancellationToken ct)
    {
        if(m.Variables.Length>512||m.Rows.Length>8192)return null;
        int n=m.Variables.Length;
        var ids=Enumerable.Range(0,m.Rows.Length).Where(i=>m.Rows[i].Lower is not null&&m.Rows[i].Lower==m.Rows[i].Upper&&m.Rows[i].Terms.Length>0).ToArray();
        int k=ids.Length;
        if(k<2||k>128||(long)k*k*(n+k+1)>2000000)return null;
        var basis=new List<(int Pivot,Q[] Row,Q[] Combination)>();
        var redundant=new List<int>();
        try
        {
            for(int i=0;i<k;i++)
            {
                ct.ThrowIfCancellationRequested();
                var row=new Q[n+1];var combination=new Q[k];combination[i]=1;
                var source=m.Rows[ids[i]];
                foreach(var (j,a) in source.Terms)row[j]=a;
                row[n]=source.Lower!.Value;
                foreach(var b in basis)
                {
                    ct.ThrowIfCancellationRequested();
                    Q a=row[b.Pivot];if(a==0)continue;
                    for(int j=0;j<=n;j++)row[j]-=a*b.Row[j];
                    for(int j=0;j<k;j++)combination[j]-=a*b.Combination[j];
                }
                int pivot=Array.FindIndex(row,0,n,x=>x!=0);
                if(pivot<0)
                {
                    if(row[n]!=0)
                    {
                        var y=new Q[m.Rows.Length];int sign=row[n].Sign;
                        for(int j=0;j<k;j++)y[ids[j]]=combination[j]*sign;
                        // Exact matrix-side contradiction check before publishing.
                        if(ExactLinear.Infeasible(m,y).Status!=Verdict.ProvenInfeasible)return null;
                        return new(m,basis.Count,redundant.ToArray(),y);
                    }
                    redundant.Add(ids[i]);continue;
                }
                Q div=row[pivot];
                for(int j=0;j<=n;j++)row[j]/=div;
                for(int j=0;j<k;j++)combination[j]/=div;
                basis.Add((pivot,row,combination));
            }
        }
        catch(OverflowException){return null;} // bounded arithmetic: keep original matrix
        if(redundant.Count==0)return null;
        var rows=m.Rows.ToArray();
        foreach(int i in redundant)rows[i]=rows[i] with{Lower=0,Upper=0,Terms=[]};
        return new(m with{Rows=rows},basis.Count,redundant.ToArray(),null);
    }

    internal Q[] Lift(Q[] y)
    {
        var prices=y.ToArray();
        foreach(int i in Redundant)prices[i]=0;
        return prices;
    }
}
