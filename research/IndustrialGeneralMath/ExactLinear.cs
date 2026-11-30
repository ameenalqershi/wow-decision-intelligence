using System.Numerics;
using WowDi.Research.Sparse;
namespace IndustrialGeneralMath;

// Null lower/upper denotes the corresponding infinity. Row coefficients are sparse.
internal sealed record Variable(string Name,Q? Lower,Q? Upper,bool Integer,Q Cost);
internal sealed record LinearRow(string Name,Q? Lower,Q? Upper,(int Column,Q Value)[] Terms);
internal sealed record LinearModel(bool Maximize,Q Offset,Variable[] Variables,LinearRow[] Rows);
internal enum Verdict { VerifiedFeasible, CertifiedGap, ProvenOptimal, ProvenInfeasible, ProvenUnbounded, Rejected }
internal sealed record Receipt(Verdict Status,Q? Objective=null,Q? Bound=null,string? Reason=null);
internal static class ExactLinear
{
    private static void Validate(LinearModel m)
    {
        if(m.Variables.Length>2000000||m.Rows.Length>2000000)throw new ArgumentException("model limit");
        if(m.Variables.Select(x=>x.Name).Distinct(StringComparer.Ordinal).Count()!=m.Variables.Length||
           m.Rows.Select(x=>x.Name).Distinct(StringComparer.Ordinal).Count()!=m.Rows.Length)throw new ArgumentException("duplicate identity");
        foreach(var v in m.Variables)if(v.Lower is {} l&&v.Upper is {} u&&l>u)throw new ArgumentException("contradictory bounds unsupported");
        long total=0;
        foreach(var r in m.Rows)
        {
            if(r.Lower is {} l&&r.Upper is {} u&&l>u)throw new ArgumentException("contradictory row unsupported");
            int prev=-1;
            total+=r.Terms.Length;if(total>10000000)throw new ArgumentException("nnz limit");
            foreach(var (j,a) in r.Terms){if(j<=prev||j>=m.Variables.Length||a.Sign==0)throw new ArgumentException("noncanonical sparse row");prev=j;}
        }
    }
    private static bool Within(Q x,Q? lo,Q? hi)=>(lo is null||x>=lo.Value)&&(hi is null||x<=hi.Value);
    private static Q Activity(LinearRow row,Q[] x)
    {
        Q sum=0;foreach(var (j,a) in row.Terms)sum+=a*x[j];return sum;
    }
    private static bool Feasible(LinearModel m,Q[] x)
    {
        if(x.Length!=m.Variables.Length)return false;
        for(int j=0;j<x.Length;j++){var v=m.Variables[j];if(!Within(x[j],v.Lower,v.Upper)||v.Integer&&!x[j].IsInteger)return false;}
        return m.Rows.All(r=>Within(Activity(r,x),r.Lower,r.Upper));
    }
    private static Q Objective(LinearModel m,Q[] x)
    {
        Q z=m.Offset;for(int j=0;j<x.Length;j++)z+=m.Variables[j].Cost*x[j];return z;
    }
    // A direct weak-duality computation, only original declared bounds. No imported or implied box.
    private static Q? Lower(LinearModel m,Q[] y,bool zeroObjective)
    {
        if(y.Length!=m.Rows.Length)return null;
        Q sense=m.Maximize?-1:1;
        var residual=m.Variables.Select(v=>zeroObjective?Q.Zero:sense*v.Cost).ToArray();
        Q b=zeroObjective?Q.Zero:sense*m.Offset;
        for(int i=0;i<y.Length;i++)
        {
            if(y[i].Sign==0)continue;
            var r=m.Rows[i];var side=y[i].Sign>0?r.Lower:r.Upper;
            if(side is null)return null; // strict certificate, no silent zeroing
            b+=y[i]*side.Value;
            foreach(var (j,a) in r.Terms)residual[j]-=y[i]*a;
        }
        for(int j=0;j<residual.Length;j++)
        {
            if(residual[j].Sign==0)continue;
            var v=m.Variables[j];var side=residual[j].Sign>0?v.Lower:v.Upper;
            if(side is null)return null;
            b+=residual[j]*side.Value;
        }
        return b;
    }
    internal static Receipt Check(LinearModel m,Q[] x,Q[]? y)
    {
        try
        {
            Validate(m);
            if(!Feasible(m,x))return new(Verdict.Rejected,Reason:"primal infeasible");
            var z=Objective(m,x);
            if(y is null)return new(Verdict.VerifiedFeasible,z);
            var b=Lower(m,y,false);
            if(b is null)return new(Verdict.VerifiedFeasible,z,Reason:"invalid or nonfinite bound witness");
            if(m.Maximize)b=-b.Value;
            if(m.Maximize?b<z:b>z)return new(Verdict.Rejected,Reason:"bound contradiction");
            return new(b==z?Verdict.ProvenOptimal:Verdict.CertifiedGap,z,b);
        }
        catch(ArgumentException e){return new(Verdict.Rejected,Reason:e.Message);}
        catch(OverflowException){return new(Verdict.Rejected,Reason:"arithmetic limit");}
    }
    // If 0 >= positive follows from all original rows and box bounds, no feasible point exists.
    internal static Receipt Infeasible(LinearModel m,Q[] y)
    {
        try{Validate(m);var b=Lower(m,y,true);return b is {} v&&v.Sign>0?new(Verdict.ProvenInfeasible):new(Verdict.Rejected,Reason:"no positive contradiction");}
        catch(ArgumentException e){return new(Verdict.Rejected,Reason:e.Message);}
        catch(OverflowException){return new(Verdict.Rejected,Reason:"arithmetic limit");}
    }
    // A feasible anchor plus a nonzero feasible recession ray improving the objective.
    // Integer-variable directions must be integral, so x+k*d is feasible for all integer k>=0.
    internal static Receipt Unbounded(LinearModel m,Q[] x,Q[] d)
    {
        try
        {
            Validate(m);
            if(!Feasible(m,x)||d.Length!=x.Length)return new(Verdict.Rejected,Reason:"invalid anchor or dimension");
            bool Direction(Q q,Q? lo,Q? hi)=>(lo is null||q.Sign>=0)&&(hi is null||q.Sign<=0);
            Q improvement=0;
            for(int j=0;j<d.Length;j++)
            {
                var v=m.Variables[j];
                if(!Direction(d[j],v.Lower,v.Upper)||v.Integer&&!d[j].IsInteger)return new(Verdict.Rejected,Reason:"column ray");
                improvement+=v.Cost*d[j];
            }
            if(m.Rows.Any(r=>!Direction(Activity(r,d),r.Lower,r.Upper)))return new(Verdict.Rejected,Reason:"row ray");
            return (m.Maximize?improvement.Sign>0:improvement.Sign<0)?new(Verdict.ProvenUnbounded):new(Verdict.Rejected,Reason:"ray does not improve");
        }
        catch(ArgumentException e){return new(Verdict.Rejected,Reason:e.Message);}
        catch(OverflowException){return new(Verdict.Rejected,Reason:"arithmetic limit");}
    }
}
