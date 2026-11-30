using System.Diagnostics;
using Highs;
using IndustrialGeneralMath;
using WowDi.Research.Sparse;

internal static class ExactPivot
{
    internal static (Q[] X,Q[] Y,int Pivots) Solve(LinearModel m,HighsBasis basis,int maxPivots=64)
    {
        if(m.Variables.Any(v=>v.Integer)||m.Variables.Length>2500||m.Rows.Length>2500||maxPivots is <1 or >256)throw new NotSupportedException("pivot profile");
        int n=m.Variables.Length,r=m.Rows.Length;
        var status=basis.colbasisstatus.Concat(basis.rowbasisstatus).ToArray();
        var lo=m.Variables.Select(v=>v.Lower).Concat(m.Rows.Select(v=>v.Lower)).ToArray();
        var hi=m.Variables.Select(v=>v.Upper).Concat(m.Rows.Select(v=>v.Upper)).ToArray();
        var watch=Stopwatch.StartNew();
        for(int iter=0;iter<=maxPivots;iter++)
        {
            if(watch.Elapsed.TotalSeconds>15)throw new NotSupportedException("pivot soft deadline");
            Array.Copy(status,0,basis.colbasisstatus,0,n);Array.Copy(status,n,basis.rowbasisstatus,0,r);
            var (x,y)=BasisRecovery.Recover(m,basis);
            var receipt=ExactLinear.Check(m,x,y);
            if(receipt.Status==Verdict.ProvenOptimal)return(x,y,iter);
            if(receipt.Status==Verdict.Rejected||iter==maxPivots)throw new NotSupportedException("no exact feasible pivot basis: "+receipt.Reason);
            var activity=new Q[r];var reduced=m.Variables.Select(v=>m.Maximize?-v.Cost:v.Cost).Concat(y).ToArray();
            for(int i=0;i<r;i++)foreach(var(j,a) in m.Rows[i].Terms){activity[i]+=a*x[j];reduced[j]-=a*y[i];}
            var z=x.Concat(activity).ToArray();
            // Bounded-variable primal simplex on A*x-s=0. Bland index order for entry/ties.
            int enter=-1;Q sign=0;
            for(int j=0;j<status.Length;j++)
            {
                if(status[j]==HighsBasisStatus.kBasic||reduced[j].Sign==0)continue;
                if(reduced[j].Sign<0&&(hi[j] is null||z[j]<hi[j])){enter=j;sign=1;break;}
                if(reduced[j].Sign>0&&(lo[j] is null||z[j]>lo[j])){enter=j;sign=-1;break;}
            }
            if(enter<0)throw new NotSupportedException("no improving exact direction");
            var basic=Enumerable.Range(0,n).Where(j=>status[j]==HighsBasisStatus.kBasic).ToArray();
            var active=Enumerable.Range(0,r).Where(i=>status[n+i]!=HighsBasisStatus.kBasic).ToArray();
            if(basic.Length!=active.Length)throw new InvalidOperationException("basis dimensions");
            var pos=basic.Select((j,k)=>(j,k)).ToDictionary(t=>t.j,t=>t.k);
            var arows=new Dictionary<int,Q>[basic.Length];var rhs=new Q[basic.Length];
            for(int k=0;k<active.Length;k++)
            {
                int i=active[k];arows[k]=[];
                foreach(var (j,a) in m.Rows[i].Terms){if(pos.TryGetValue(j,out int p))arows[k].Add(p,a);if(j==enter)rhs[k]-=a*sign;}
                if(enter==n+i)rhs[k]+=sign;
            }
            var d=new Q[n+r];d[enter]=sign;
            var direction=Eliminate(arows,rhs);
            for(int k=0;k<basic.Length;k++)d[basic[k]]=direction[k];
            for(int i=0;i<r;i++)if(status[n+i]==HighsBasisStatus.kBasic){foreach(var (j,a) in m.Rows[i].Terms)d[n+i]+=a*d[j];}
            // Include the entering variable's own opposite bound as a possible bound flip.
            int leave=-1;Q? step=null;
            for(int j=0;j<d.Length;j++)
            {
                if(j!=enter&&status[j]!=HighsBasisStatus.kBasic||d[j].Sign==0)continue;
                Q? edge=d[j].Sign>0?hi[j]:lo[j];
                if(edge is null)continue;
                Q t=(edge.Value-z[j])/d[j];
                if(t.Sign<0)throw new InvalidOperationException("negative ratio");
                if(step is null||t<step||t==step&&j<leave){step=t;leave=j;}
            }
            if(step is null)throw new NotSupportedException("unbounded direction not certified");
            var next=z.Select((v,j)=>v+step.Value*d[j]).ToArray();
            var checkedNext=ExactLinear.Check(m,next[..n],null);
            if(checkedNext.Status!=Verdict.VerifiedFeasible||receipt.Objective is not {} old||checkedNext.Objective is not {} newValue||
               (m.Maximize?newValue<old:newValue>old))throw new InvalidOperationException("pivot witness");
            // Exact row activity cross-check, including all nonbasic row variables.
            for(int i=0;i<r;i++){Q sum=0;foreach(var(j,a) in m.Rows[i].Terms)sum+=a*next[j];if(sum!=next[n+i])throw new InvalidOperationException("pivot row direction");}
            status[leave]=d[leave].Sign>0?HighsBasisStatus.kUpper:HighsBasisStatus.kLower;
            if(leave!=enter)status[enter]=HighsBasisStatus.kBasic;
        }
        throw new NotSupportedException("pivot budget");
    }
    private static Q[] Eliminate(Dictionary<int,Q>[] a,Q[] b)
    {
        int n=a.Length;long ops=0;
        for(int k=0;k<n;k++)
        {
            int pivot=-1,best=int.MaxValue;
            for(int i=k;i<n;i++)if(a[i].ContainsKey(k)&&a[i].Count<best){pivot=i;best=a[i].Count;}
            if(pivot<0)throw new InvalidOperationException("singular direction");
            (a[k],a[pivot])=(a[pivot],a[k]);(b[k],b[pivot])=(b[pivot],b[k]);
            for(int i=k+1;i<n;i++)
            {
                if(!a[i].Remove(k,out var v))continue;
                Q f=v/a[k][k];
                foreach(var(j,c) in a[k]){if(j<=k)continue;if(++ops>5000000)throw new NotSupportedException("direction arithmetic budget");Q q=a[i].GetValueOrDefault(j)-f*c;if(q.Sign==0)a[i].Remove(j);else a[i][j]=q;}
                b[i]-=f*b[k];
            }
        }
        var d=new Q[n];
        for(int i=n-1;i>=0;i--){Q z=b[i];foreach(var(j,v) in a[i])if(j>i)z-=v*d[j];d[i]=z/a[i][i];}
        return d;
    }
}
