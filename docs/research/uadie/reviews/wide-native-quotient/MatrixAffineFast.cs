internal static class MatrixAffineFast
{
    private const long Limit=1L<<50;
    private static Int128 Gcd(Int128 a,Int128 b){while(b!=0){Int128 c=a%b;a=b;b=c;}return a;}
    private const int MaxOps=MatrixAffine.MaxOps;
    private static long[][] Dense(IntegralMatrix m)=>m.Rows.Where(r=>r.L==r.U).Select(r=>{
        var a=new long[m.N+1];for(int k=0;k<r.Index.Length;k++)a[r.Index[k]]=r.Coeff[k];a[m.N]=r.L;return a;
    }).ToArray();
    private static (long[][] Rows,int[] Pivots,AffineOp[] Ops)? Eliminate(IntegralMatrix m){
        int n=m.N;var rows=Dense(m);int e=rows.Length;
        var pivots=Enumerable.Repeat(-1,e).ToArray();var ops=new List<AffineOp>();
        for(int col=0;col<n;col++){
            int pivot=-1;
            for(int i=0;i<e;i++)if(pivots[i]<0&&rows[i][col]!=0&&(pivot<0||Math.Abs(rows[i][col])<Math.Abs(rows[pivot][col])))pivot=i;
            if(pivot<0)continue;pivots[pivot]=col;
            for(int i=0;i<e;i++){
                if(i==pivot||rows[i][col]==0)continue;
                long a=rows[pivot][col],b=-rows[i][col];
                var z=new Int128[n+1];Int128 g=0;
                for(int k=0;k<=n;k++){z[k]=(Int128)a*rows[i][k]+(Int128)b*rows[pivot][k];g=Gcd(g,Int128.Abs(z[k]));}
                if(g==0)g=1;
                // Divide by a common factor of the two multipliers first to fit the transcript.
                // If the row gcd is too large, use divisor1 and abstain on excessive coefficients.
                if(g>Limit)g=1;
                for(int k=0;k<=n;k++){z[k]/=g;if(Int128.Abs(z[k])>Limit)return null;rows[i][k]=(long)z[k];}
                ops.Add(new(i,pivot,a,b,(long)g));if(ops.Count>MaxOps)return null;
            }
        }
        return(rows,pivots,ops.ToArray());
    }
    internal static AffineSideProof? Produce(IntegralMatrix m,int gate=256){
        MatrixAdmission.Check(m);if(!MatrixAffine.Envelope(m))return null;
        var result=Eliminate(m);if(result==null)return null;
        var (eq,pivots,ops)=result.Value;int n=m.N;
        var side=m.Rows.Where(r=>r.L!=r.U).ToArray();var sops=new List<AffineSideOp>();var transformed=new List<WeightedRow>();
        for(int h=0;h<side.Length;h++){
            var row=side[h];var a=new long[n];for(int k=0;k<row.Index.Length;k++)a[row.Index[k]]=row.Coeff[k];
            long l=row.L,u=row.U;
            for(int i=0;i<eq.Length;i++){
                int k=pivots[i];if(k<0||a[k]==0)continue;
                long c=Math.Abs(eq[i][k]),b=-a[k]*Math.Sign(eq[i][k]);
                var v=new Int128[n];Int128 lo=(Int128)c*l+(Int128)b*eq[i][n],hi=(Int128)c*u+(Int128)b*eq[i][n];
                Int128 g=Gcd(Int128.Abs(lo),Int128.Abs(hi));
                for(int j=0;j<n;j++){v[j]=(Int128)c*a[j]+(Int128)b*eq[i][j];g=Gcd(g,Int128.Abs(v[j]));}
                if(g==0||g>Limit)g=1;
                lo/=g;hi/=g;if(Int128.Abs(lo)>Limit||Int128.Abs(hi)>Limit)return null;
                l=(long)lo;u=(long)hi;
                for(int j=0;j<n;j++){v[j]/=g;if(Int128.Abs(v[j])>Limit)return null;a[j]=(long)v[j];}
                sops.Add(new(h,i,c,b,(long)g));if(sops.Count>MaxOps)return null;
            }
            var ix=Enumerable.Range(0,n).Where(i=>a[i]!=0).ToArray();transformed.Add(new(ix,ix.Select(i=>a[i]).ToArray(),l,u));
        }
        var rows=eq.Select(a=>{var ix=Enumerable.Range(0,n).Where(i=>a[i]!=0).ToArray();return new WeightedRow(ix,ix.Select(i=>a[i]).ToArray(),a[n],a[n]);}).Concat(transformed).ToArray();
        var reduced=m with{Rows=rows};
        try{MatrixAdmission.Check(reduced);}catch(Exception ex)when(ex is ArgumentException or OverflowException){return null;}
        var inner=Prepared(reduced,eq,pivots,gate);if(inner==null)return null;
        return new(MatrixAdmission.Digest(m),ops,pivots,sops.ToArray(),reduced,inner);
    }
    private static AffineProof? Prepared(IntegralMatrix m,long[][] rows,int[] pivots,int workLimit){
        if(workLimit<1||workLimit>MatrixAffine.MaxWork)throw new ArgumentException("work limit");
        int n=m.N,e=rows.Length;
        int rank=pivots.Count(v=>v>=0);string digest=MatrixAdmission.Digest(m);
        if(rows.Any(a=>a.Take(n).All(v=>v==0)&&a[n]!=0))return new(digest,Array.Empty<AffineOp>(),pivots,"Infeasible",null,null,rank,0,0);
        var parent=Enumerable.Range(0,n).ToArray();
        int Root(int k){while(parent[k]!=k){parent[k]=parent[parent[k]];k=parent[k];}return k;}
        void Link(int[] a){for(int i=1;i<a.Length;i++)parent[Root(a[i])]=Root(a[0]);}
        foreach(var a in rows)Link(Enumerable.Range(0,n).Where(k=>a[k]!=0).ToArray());
        var inequalities=m.Rows.Where(r=>r.L!=r.U).ToArray();foreach(var row in inequalities)Link(row.Index);
        if(inequalities.Any(r=>r.Index.Length==0&&(r.L>0||r.U<0)))return new(digest,Array.Empty<AffineOp>(),pivots,"Infeasible",null,null,rank,0,0);
        var groups=Enumerable.Range(0,n).GroupBy(Root).Select(g=>g.ToArray()).ToArray();
        var pivotSet=pivots.Where(v=>v>=0).ToHashSet();int work=0;
        var products=new List<int>();
        foreach(var g in groups){
            int count=1;foreach(int k in g.Where(k=>!pivotSet.Contains(k))){long w=m.Upper[k]-m.Lower[k]+1;if(w>workLimit/count)return null;count*=checked((int)w);}
            work+=count;if(work>workLimit)return null;products.Add(count);
        }
        var x=new long[n];var groupId=new int[n];for(int i=0;i<groups.Length;i++)foreach(int k in groups[i])groupId[k]=i;
        for(int c=0;c<groups.Length;c++){
            var g=groups[c];var free=g.Where(k=>!pivotSet.Contains(k)).ToArray();var eq=Enumerable.Range(0,e).Where(i=>pivots[i]>=0&&groupId[pivots[i]]==c).ToArray();
            var side=inequalities.Where(row=>row.Index.Length>0&&groupId[row.Index[0]]==c).ToArray();
            long[]? bestX=null;Int128 best=0;
            void Visit(int d){
                if(d<free.Length){int k=free[d];for(long v=m.Lower[k];v<=m.Upper[k];v++){x[k]=v;Visit(d+1);}return;}
                foreach(int i in eq){
                    int k=pivots[i];Int128 value=rows[i][n];foreach(int j in free)value-=(Int128)rows[i][j]*x[j];
                    long a=rows[i][k];if(value%a!=0)return;value/=a;if(value<m.Lower[k]||value>m.Upper[k])return;x[k]=(long)value;
                }
                foreach(var row in side){Int128 value=0;for(int j=0;j<row.Index.Length;j++)value+=(Int128)row.Coeff[j]*x[row.Index[j]];if(value<row.L||value>row.U)return;}
                Int128 cost=0;foreach(int k in g)cost+=(Int128)m.Cost[k]*x[k];
                if(bestX==null||(m.Sense=="min"?cost<best:cost>best)){best=cost;bestX=g.Select(k=>x[k]).ToArray();}
            }
            Visit(0);
            if(bestX==null)return new(digest,Array.Empty<AffineOp>(),pivots,"Infeasible",null,null,rank,groups.Length,work);
            for(int i=0;i<g.Length;i++)x[g[i]]=bestX[i];
        }
        return new(digest,Array.Empty<AffineOp>(),pivots,"Optimal",MatrixAdmission.Value(m,x),x,rank,groups.Length,work);
    }
}
