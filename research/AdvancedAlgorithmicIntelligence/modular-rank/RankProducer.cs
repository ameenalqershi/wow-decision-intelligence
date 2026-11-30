using System.Numerics;
using WowDi.Research.Sparse;
namespace AdvancedResearch.Rank;
internal static class RankProducer
{
    private static int Mod(long n,int p)=>(int)((n%p+p)%p);
    private static int Pow(int x,int e,int p)
    {
        int result=1;while(e>0){if((e&1)!=0)result=Mod((long)result*x,p);x=Mod((long)x*x,p);e>>=1;}return result;
    }
    private static int? Residue(Q q,int p)
    {
        int d=(int)(q.D%p);if(d==0)return null;
        return Mod((long)(int)(q.N%p)*Pow(d,p-2,p),p);
    }
    internal static RankWitness? Discover(SparseMatrix a,int p,CancellationToken ct)
    {
        if(!Admission.Prime(p)||Admission.Upper(a,ct) is not {} upper)return null;
        var basis=new Dictionary<int,SortedDictionary<int,int>>();
        var rows=new List<int>();var columns=new List<int>();long work=0,fill=0;
        var cover=CoverProducer.Discover(a,upper,ct);
        RankWitness Result()=>new(p,rows.ToArray(),columns.ToArray(),cover);
        for(int i=0;i<a.Rows.Length&&rows.Count<upper;i++)
        {
            ct.ThrowIfCancellationRequested();
            var v=new SortedDictionary<int,int>();bool usable=true;
            foreach(var (j,q) in a.Rows[i])
            {
                ct.ThrowIfCancellationRequested();
                if(++work>Admission.MaxWork)return Result();
                var r=Residue(q,p);if(r is null){usable=false;break;}if(r!=0)v.Add(j,r.Value);
            }
            if(!usable)continue;
            while(v.Count>0)
            {
                ct.ThrowIfCancellationRequested();
                var first=v.First();
                if(!basis.TryGetValue(first.Key,out var pivot))
                {
                    if(fill+v.Count>Admission.MaxFill||work+v.Count>Admission.MaxWork)return Result();
                    int inverse=Pow(first.Value,p-2,p);
                    var normalized=new SortedDictionary<int,int>();
                    foreach(var (j,c) in v)normalized.Add(j,Mod((long)c*inverse,p));
                    work+=v.Count;fill+=v.Count;basis.Add(first.Key,normalized);
                    rows.Add(i);columns.Add(first.Key);break;
                }
                foreach(var (j,c) in pivot)
                {
                    ct.ThrowIfCancellationRequested();
                    if(++work>Admission.MaxWork)return Result();
                    int next=Mod(v.GetValueOrDefault(j)-(long)first.Value*c,p);
                    if(next==0)v.Remove(j);else v[j]=next;
                    if(fill+v.Count>Admission.MaxFill)return Result();
                }
            }
        }
        return Result();
    }
}
