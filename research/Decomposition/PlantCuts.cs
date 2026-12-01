using WowDi.Research.Sparse;

namespace WowDi.Research.Decomposition;

/// <summary>(l,S) inequalities for the plant's product flows (Barany, Van Roy &amp; Wolsey 1984), adapted to served demand
/// z &lt;= dem: for product p, period l and S ⊆ {0..l}:  Σ_{t∈S} x_pt  &lt;=  Σ_{t∈S} D(t,l)·y_pt + f_pl,
/// D(t,l) = Σ_{k=t..l} Σ_c dem_pck. Validity: x_pt is either shipped in [t,l] (at most D(t,l), and only when y_pt=1, since
/// y_pt=0 forces x_pt=0) or still in stock at l; there is no initial finished stock. Every integer-feasible plan satisfies
/// every cut, so the integer problem is unchanged and an LP bound of the tightened model bounds the original optimum.
/// Separation is exact for fixed (p,l): S = {t &lt;= l : x*_pt &gt; D(t,l) y*_pt}.</summary>
public static class PlantCuts
{
    public static long D(PlantV2 g,int p,int t,int l){long s=0;for(int k=t;k<=l;k++)for(int c=0;c<g.C;c++)s+=g.Dem[p,c,k];return s;}

    public static List<(int[] Cols,long[] Vals,long Upper)> Separate(PlantV2 g,double[] x,double eps=1e-6)
    {
        var cuts=new List<(int[],long[],long)>();
        for(int p=0;p<g.P;p++)for(int l=0;l<g.T;l++)
        {
            var cols=new List<int>();var vals=new List<long>();double lhs=0;
            for(int t=0;t<=l;t++)
            {
                var d=D(g,p,t,l);double xv=x[g.X(p,t)],yv=x[g.Y(p,t)];
                if(xv>d*yv+eps){cols.Add(g.X(p,t));vals.Add(1);if(d>0){cols.Add(g.Y(p,t));vals.Add(-d);}lhs+=xv-d*yv;}
            }
            if(cols.Count==0)continue;
            if(lhs-x[g.F(p,l)]>eps){cols.Add(g.F(p,l));vals.Add(-1);cuts.Add((cols.ToArray(),vals.ToArray(),0));}
        }
        return cuts;
    }

    /// <summary>Exact check that an integer plan satisfies every cut (runtime guard against an invalid cut).</summary>
    public static int Violations(PlantV2 g,long[] plan)=>g.Cuts.Count(c=>{long s=0;for(int k=0;k<c.Cols.Length;k++)s+=c.Vals[k]*plan[c.Cols[k]];return s>c.Upper;});
}
