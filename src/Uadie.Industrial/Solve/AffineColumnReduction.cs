using IndustrialGeneralMath;
using WowDi.Research.Sparse;
namespace WowDi.IndustrialPlanning;

// Bounded exact elimination with a retained row for the eliminated box.
// Equality row identities and the ordering of all rows are preserved.
internal sealed class AffineColumnReduction
{
    private sealed record Pivot(LinearModel Before,int Row,int Column,Q A,Q Rhs,(int Row,Q Coefficient)[] Incidence);
    private readonly Pivot[] pivots;
    internal LinearModel Model {get;}
    internal int Count=>pivots.Length;
    internal long OriginalBits=>CoefficientBits(pivots[0].Before);
    internal long ReducedBits=>CoefficientBits(Model);
    private AffineColumnReduction(LinearModel model,Pivot[] pivots){Model=model;this.pivots=pivots;}

    internal static AffineColumnReduction? Apply(LinearModel input,CancellationToken ct)
    {
        // Avoid displacing the established small-model paths. Bound the
        // exact producer work; never accept fill-in or unsupported arithmetic.
        if(input.Maximize||input.Variables.Length is <8 or >512||input.Rows.Length>1024||
            input.Rows.Sum(r=>(long)r.Terms.Length)>20000)return null;
        var m=input;var steps=new List<Pivot>();int attempts=0;
        while(steps.Count<16&&m.Variables.Length>1&&attempts<256)
        {
            ct.ThrowIfCancellationRequested();
            var columns=Enumerable.Range(0,m.Variables.Length).Select(_=>new List<(int Row,Q Coefficient)>()).ToArray();
            for(int i=0;i<m.Rows.Length;i++)
                foreach(var (j,a) in m.Rows[i].Terms)columns[j].Add((i,a));
            long nnz=m.Rows.Sum(r=>(long)r.Terms.Length);
            bool changed=false;
            for(int i=0;i<m.Rows.Length&&!changed&&attempts<256;i++)
            {
                ct.ThrowIfCancellationRequested();
                var r=m.Rows[i];
                if(r.Lower is not {} rhs||r.Lower!=r.Upper||r.Terms.Length is <2 or >8)continue;
                foreach(var (p,a) in r.Terms.OrderBy(t=>columns[t.Column].Count).ThenBy(t=>t.Column))
                {
                    ct.ThrowIfCancellationRequested();
                    if(attempts++>=256)break;
                    var v=m.Variables[p];
                    if(v.Lower is not {} lo||v.Upper is not {} hi||lo==hi||columns[p].Count<2)continue;
                    try
                    {
                        // Eliminate an integer column only if the substitution
                        // maps every integer assignment of all other terms to an integer.
                        if(v.Integer&&(!(rhs/a).IsInteger||r.Terms.Any(t=>t.Column!=p&&
                            (!m.Variables[t.Column].Integer||!(t.Value/a).IsInteger))))continue;
                        var next=Substitute(m,i,p,a,rhs,lo,hi,ct);
                        if(next.Rows.Sum(t=>(long)t.Terms.Length)>nnz||
                            CoefficientBits(next)>256||!NativeRange(next))continue;
                        steps.Add(new(m,i,p,a,rhs,columns[p].ToArray()));
                        m=next;changed=true;break;
                    }
                    catch(OverflowException){/* abandon this candidate; source unchanged */}
                }
            }
            if(!changed)break;
        }
        return steps.Count==0?null:new(m,steps.ToArray());
    }

    private static long CoefficientBits(LinearModel m)
    {
        long max=0;
        void Count(Q? q){if(q is {} v)max=Math.Max(max,Math.Max(System.Numerics.BigInteger.Abs(v.N).GetBitLength(),v.D.GetBitLength()));}
        Count(m.Offset);
        foreach(var v in m.Variables){Count(v.Cost);Count(v.Lower);Count(v.Upper);}
        foreach(var r in m.Rows){Count(r.Lower);Count(r.Upper);foreach(var t in r.Terms)Count(t.Value);}
        return max;
    }
    private static bool NativeRange(LinearModel m)
    {
        bool Good(Q x){double v=x.ToDouble();return double.IsFinite(v)&&Math.Abs(v)<1e20&&(x==0||v!=0);}
        return m.Variables.All(v=>Good(v.Cost)&&Good(v.Lower!.Value)&&Good(v.Upper!.Value))&&
            m.Rows.All(r=>(r.Lower is not {} l||Good(l))&&(r.Upper is not {} u||Good(u))&&r.Terms.All(t=>Good(t.Value)));
    }

    private static LinearModel Substitute(LinearModel m,int row,int p,Q a,Q rhs,Q lo,Q hi,CancellationToken ct)
    {
        int Map(int j)=>j<p?j:j-1;
        var eq=m.Rows[row];var others=eq.Terms.Where(t=>t.Column!=p).ToArray();
        var co=others.ToDictionary(t=>t.Column,t=>t.Value/a);
        Q constant=rhs/a,c=m.Variables[p].Cost;
        var vars=m.Variables.Where((_,j)=>j!=p).Select((v,j)=>{
            int old=j<p?j:j+1;return v with{Cost=v.Cost-c*co.GetValueOrDefault(old)};
        }).ToArray();
        var rows=new LinearRow[m.Rows.Length];
        for(int i=0;i<rows.Length;i++)
        {
            ct.ThrowIfCancellationRequested();
            var r=m.Rows[i];
            if(i==row)
            {
                Q left=rhs-a*lo,right=rhs-a*hi;
                rows[i]=r with{Lower=Q.Min(left,right),Upper=Q.Max(left,right),
                    Terms=others.Select(t=>(Map(t.Column),t.Value)).ToArray()};
                continue;
            }
            var terms=r.Terms.ToDictionary(t=>t.Column,t=>t.Value);
            Q b=terms.GetValueOrDefault(p);terms.Remove(p);
            if(b!=0)foreach(var (j,q) in co)terms[j]=terms.GetValueOrDefault(j)-b*q;
            Q shift=b*constant;
            rows[i]=r with{Lower=r.Lower-shift,Upper=r.Upper-shift,
                Terms=terms.Where(t=>t.Value!=0).OrderBy(t=>t.Key).Select(t=>(Map(t.Key),t.Value)).ToArray()};
        }
        return m with{Variables=vars,Rows=rows,Offset=m.Offset+c*constant};
    }

    internal Q[] Recover(Q[] reduced)
    {
        var x=reduced;
        for(int k=pivots.Length-1;k>=0;k--)
        {
            var s=pivots[k];var full=new Q[x.Length+1];
            for(int j=0;j<full.Length;j++)if(j!=s.Column)full[j]=x[j<s.Column?j:j-1];
            Q rhs=s.Rhs;
            foreach(var(j,a) in s.Before.Rows[s.Row].Terms)if(j!=s.Column)rhs-=a*full[j];
            full[s.Column]=rhs/s.A;x=full;
        }
        return x;
    }
    internal Variable[] OriginalVariables=>pivots[0].Before.Variables;
    internal Q[] Lift(Q[] reduced,bool exclusion)
    {
        var y=reduced.ToArray();
        for(int k=pivots.Length-1;k>=0;k--)
        {
            var p=pivots[k];Q residual=exclusion?Q.Zero:p.Before.Variables[p.Column].Cost;
            foreach(var(i,b) in p.Incidence)if(i!=p.Row)residual-=y[i]*b;
            // Transformed row price t enforces the original pivot box.
            // Original residual for the eliminated column is -a*t.
            y[p.Row]+=residual/p.A;
        }
        return y;
    }
}
