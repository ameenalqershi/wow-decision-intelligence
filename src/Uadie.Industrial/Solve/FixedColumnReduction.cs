using IndustrialGeneralMath;
using WowDi.Research.Sparse;
namespace WowDi.IndustrialPlanning;

public sealed record StudyReduction(int OriginalVariables,int ReducedVariables,long OriginalNonzeros,long ReducedNonzeros,int? EqualityRank=null,int? RedundantEqualityRows=null,int? AffinePivots=null,long? AffineOriginalBits=null,long? AffineReducedBits=null);
internal sealed record FixedColumnReduction(LinearModel Model,Dictionary<string,Q> Fixed,StudyReduction? Statistics)
{
    internal static FixedColumnReduction Apply(LinearModel m,CancellationToken ct)
    {
        var fixedValues=new Dictionary<string,Q>(StringComparer.Ordinal);
        var index=new int[m.Variables.Length];var values=new Q[m.Variables.Length];
        var free=new List<Variable>();Q offset=m.Offset;
        for(int j=0;j<m.Variables.Length;j++)
        {
            ct.ThrowIfCancellationRequested();
            var v=m.Variables[j];
            if(v.Lower is {} lo&&v.Upper==lo)
            {
                Admission.Require(!v.Integer||lo.IsInteger,"Nonintegral fixed integer column.");
                index[j]=-1;values[j]=lo;
                if(lo!=0)fixedValues.Add(v.Name,lo);
                offset+=lo*v.Cost;
            }
            else {index[j]=free.Count;free.Add(v);}
        }
        if(free.Count==m.Variables.Length)return new(m,fixedValues,null);
        var rows=new LinearRow[m.Rows.Length];long before=0,after=0;
        for(int i=0;i<rows.Length;i++)
        {
            ct.ThrowIfCancellationRequested();
            var row=m.Rows[i];var terms=new List<(int,Q)>();Q shift=0;before+=row.Terms.Length;
            foreach(var (j,a) in row.Terms)
            {
                if(index[j]<0)shift+=a*values[j];
                else terms.Add((index[j],a));
            }
            after+=terms.Count;
            rows[i]=row with{Lower=row.Lower is {} l?l-shift:null,Upper=row.Upper is {} u?u-shift:null,Terms=terms.ToArray()};
        }
        return new(m with{Variables=free.ToArray(),Rows=rows,Offset=offset},fixedValues,new(m.Variables.Length,free.Count,before,after));
    }
}
