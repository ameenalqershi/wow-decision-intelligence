using IndustrialGeneralMath;
using WowDi.Research.Sparse;
namespace AdvancedResearch.Span;
internal static class SpanProducer
{
    private sealed record Basis(SortedDictionary<int,Q> Row,SortedDictionary<int,Q> Origin,Q Rhs);
    // Exact sparse elimination. Every basis row carries a combination of retained original equations.
    internal static SpanPlan Discover(LinearModel m,CancellationToken ct)
    {
        if(!SpanProof.Admitted(m,ct))return new([]);
        var basis=new Dictionary<int,Basis>();var plan=new List<Combination>();
        long work=0,fill=0,witnessSize=0;
        SpanPlan Finish(Combination? contradiction=null)
        {
            var result=new SpanPlan(plan.ToArray(),contradiction);
            return SpanProof.Verify(m,result,ct)?result:new([]);
        }
        bool Add(SortedDictionary<int,Q> dst,int j,Q delta)
        {
            ct.ThrowIfCancellationRequested();
            if(++work>SpanProof.MaxWork)return false;
            Q next=dst.GetValueOrDefault(j)+delta;
            if(next==0)dst.Remove(j);else dst[j]=next;
            return true;
        }
        for(int i=0;i<m.Rows.Length;i++)
        {
            ct.ThrowIfCancellationRequested();
            var original=m.Rows[i];if(!SpanProof.Equality(original))continue;
            try
            {
                var v=new SortedDictionary<int,Q>();foreach(var (j,a) in original.Terms){if(!Add(v,j,a))return Finish();}
                var origin=new SortedDictionary<int,Q>();Q rhs=original.Lower!.Value;
                // v = original - sum(origin[j]*originalRow[j]).
                while(v.Count>0)
                {
                    var (pivot,a)=v.First();
                    if(!basis.TryGetValue(pivot,out var b))
                    {
                        var expression=new SortedDictionary<int,Q>();
                        if(!Add(expression,i,1/a))return Finish();
                        foreach(var (j,w) in origin)if(!Add(expression,j,-w/a))return Finish();
                        var normalized=new SortedDictionary<int,Q>();
                        foreach(var (j,c) in v)if(!Add(normalized,j,c/a))return Finish();
                        if(expression.Count>SpanProof.MaxWitness||fill+normalized.Count+expression.Count>SpanProof.MaxFill)return Finish();
                        var normalizedRhs=rhs/a;
                        basis.Add(pivot,new(normalized,expression,normalizedRhs));fill+=normalized.Count+expression.Count;
                        break;
                    }
                    foreach(var (j,c) in b.Row)if(!Add(v,j,-a*c))return Finish();
                    foreach(var (j,w) in b.Origin)if(!Add(origin,j,a*w))return Finish();
                    rhs-=a*b.Rhs;
                    if(origin.Count>SpanProof.MaxWitness||fill+v.Count+origin.Count>SpanProof.MaxFill)return Finish();
                }
                if(v.Count!=0)continue;
                var combination=new Combination(i,origin.Select(x=>(x.Key,x.Value)).ToArray());
                if(witnessSize+origin.Count>SpanProof.MaxFill)return Finish();
                if(rhs!=0)return Finish(combination);
                plan.Add(combination);witnessSize+=origin.Count;
            }
            catch(OverflowException){return Finish();}
        }
        return Finish();
    }
}
