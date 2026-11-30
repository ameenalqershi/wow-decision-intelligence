using Highs;
using WowDi.Research.Sparse;
using IndustrialGeneralMath;
internal static class BasisRecovery
{
    private static Q Side(HighsBasisStatus status,Q? lo,Q? hi)
    {
        if(lo is {} l&&hi is {} u&&l==u)return l;
        return status switch{
            HighsBasisStatus.kLower=>lo??throw new InvalidOperationException("missing lower"),
            HighsBasisStatus.kUpper=>hi??throw new InvalidOperationException("missing upper"),
            HighsBasisStatus.kZero=>lo is null&&hi is null?Q.Zero:throw new InvalidOperationException("ambiguous zero status"),
            _=>throw new InvalidOperationException("unsupported nonbasic status")};
    }
    internal static (Q[] X,Q[] Y) Recover(LinearModel m,HighsBasis basis)
    {
        var cols=basis.colbasisstatus;var rows=basis.rowbasisstatus;
        if(cols.Length!=m.Variables.Length||rows.Length!=m.Rows.Length)throw new InvalidOperationException("basis dimensions");
        var basic=Enumerable.Range(0,cols.Length).Where(j=>cols[j]==HighsBasisStatus.kBasic).ToArray();
        var active=Enumerable.Range(0,rows.Length).Where(i=>rows[i]!=HighsBasisStatus.kBasic).ToArray();
        if(basic.Length!=active.Length||basic.Length>2500)throw new NotSupportedException("basis profile: "+basic.Length+" basic columns, "+active.Length+" active rows");
        var pos=basic.Select((j,k)=>(j,k)).ToDictionary(p=>p.j,p=>p.k);
        var x=new Q[cols.Length];var y=new Q[rows.Length];
        for(int j=0;j<cols.Length;j++)if(cols[j]!=HighsBasisStatus.kBasic)x[j]=Side(cols[j],m.Variables[j].Lower,m.Variables[j].Upper);
        int n=basic.Length;var a=new Dictionary<int,Q>[n];var at=new Dictionary<int,Q>[n];var b=new Q[n];var c=new Q[n];
        for(int k=0;k<n;k++){a[k]=[];at[k]=[];c[k]=m.Maximize?Q.Zero-m.Variables[basic[k]].Cost:m.Variables[basic[k]].Cost;}
        for(int k=0;k<n;k++)
        {
            var r=m.Rows[active[k]];b[k]=Side(rows[active[k]],r.Lower,r.Upper);
            foreach(var (j,v) in r.Terms)
                if(pos.TryGetValue(j,out int t)){a[k].Add(t,v);at[t].Add(k,v);}
                else b[k]-=v*x[j];
        }
        var p=Solve(a,b);var d=Solve(at,c);
        for(int k=0;k<n;k++){x[basic[k]]=p[k];y[active[k]]=d[k];}
        return(x,y);
    }
    // Exact sparse Gaussian elimination; basis selection is untrusted. No status is certified here.
    private static Q[] Solve(Dictionary<int,Q>[] rows,Q[] b)
    {
        int n=rows.Length;long ops=0;
        for(int k=0;k<n;k++)
        {
            int pivot=-1,best=int.MaxValue;
            for(int i=k;i<n;i++)if(rows[i].ContainsKey(k)&&rows[i].Count<best){pivot=i;best=rows[i].Count;}
            if(pivot<0)throw new InvalidOperationException("singular exact basis");
            (rows[k],rows[pivot])=(rows[pivot],rows[k]);(b[k],b[pivot])=(b[pivot],b[k]);
            Q diagonal=rows[k][k];
            for(int i=k+1;i<n;i++)
            {
                if(!rows[i].Remove(k,out var v))continue;
                Q factor=v/diagonal;
                foreach(var (j,a) in rows[k])
                {
                    if(j<=k)continue;
                    if(++ops>5000000)throw new NotSupportedException("basis arithmetic budget");
                    Q next=rows[i].GetValueOrDefault(j)-factor*a;
                    if(next.Sign==0)rows[i].Remove(j);else rows[i][j]=next;
                }
                b[i]-=factor*b[k];
            }
        }
        var x=new Q[n];
        for(int i=n-1;i>=0;i--)
        {
            Q rhs=b[i];foreach(var (j,a) in rows[i])if(j>i)rhs-=a*x[j];
            x[i]=rhs/rows[i][i];
        }
        return x;
    }
}
