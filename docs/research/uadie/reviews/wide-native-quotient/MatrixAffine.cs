using System.Numerics;
internal record AffineOp(int Target,int Source,long A,long B,long Divide);
internal record AffineProof(string Digest,AffineOp[] Ops,int[] Pivots,string Status,long? Value,long[]? X,int Rank,int Groups,int Work);
internal static class MatrixAffine
{
    internal const int MaxN=128,MaxRows=128,MaxOps=16384,MaxWork=65536;
    private const long Limit=1L<<50;
    internal static bool Envelope(IntegralMatrix m)=>m.N is >0 and <=MaxN&&m.Rows.Length<=MaxRows&&m.Rows.Any(r=>r.L==r.U);
    private static long[][] Dense(IntegralMatrix m)=>m.Rows.Where(r=>r.L==r.U).Select(r=>{
        var a=new long[m.N+1];for(int k=0;k<r.Index.Length;k++)a[r.Index[k]]=r.Coeff[k];a[m.N]=r.L;return a;
    }).ToArray();
    internal static AffineProof? Produce(IntegralMatrix m,int workLimit=MaxWork){
        if(workLimit<1||workLimit>MaxWork)throw new ArgumentException("work limit");
        MatrixAdmission.Check(m);if(!Envelope(m))return null;
        int n=m.N;var rows=Dense(m);int e=rows.Length;
        var pivots=Enumerable.Repeat(-1,e).ToArray();var ops=new List<AffineOp>();
        for(int col=0;col<n;col++){
            int pivot=-1;
            for(int i=0;i<e;i++)if(pivots[i]<0&&rows[i][col]!=0&&(pivot<0||Math.Abs(rows[i][col])<Math.Abs(rows[pivot][col])))pivot=i;
            if(pivot<0)continue;pivots[pivot]=col;
            for(int i=0;i<e;i++){
                if(i==pivot||rows[i][col]==0)continue;
                long a=rows[pivot][col],b=-rows[i][col];
                var z=new BigInteger[n+1];BigInteger g=0;
                for(int k=0;k<=n;k++){z[k]=(BigInteger)a*rows[i][k]+(BigInteger)b*rows[pivot][k];g=BigInteger.GreatestCommonDivisor(g,BigInteger.Abs(z[k]));}
                if(g==0)g=1;
                // Divide by a common factor of the two multipliers first to fit the transcript.
                // If the row gcd is too large, use divisor1 and abstain on excessive coefficients.
                if(g>Limit)g=1;
                for(int k=0;k<=n;k++){z[k]/=g;if(BigInteger.Abs(z[k])>Limit)return null;rows[i][k]=(long)z[k];}
                ops.Add(new(i,pivot,a,b,(long)g));if(ops.Count>MaxOps)return null;
            }
        }
        int rank=pivots.Count(v=>v>=0);string digest=MatrixAdmission.Digest(m);
        if(rows.Any(a=>a.Take(n).All(v=>v==0)&&a[n]!=0))return new(digest,ops.ToArray(),pivots,"Infeasible",null,null,rank,0,0);
        var parent=Enumerable.Range(0,n).ToArray();
        int Root(int k){while(parent[k]!=k){parent[k]=parent[parent[k]];k=parent[k];}return k;}
        void Link(int[] a){for(int i=1;i<a.Length;i++)parent[Root(a[i])]=Root(a[0]);}
        foreach(var a in rows)Link(Enumerable.Range(0,n).Where(k=>a[k]!=0).ToArray());
        var inequalities=m.Rows.Where(r=>r.L!=r.U).ToArray();foreach(var row in inequalities)Link(row.Index);
        if(inequalities.Any(r=>r.Index.Length==0&&(r.L>0||r.U<0)))return new(digest,ops.ToArray(),pivots,"Infeasible",null,null,rank,0,0);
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
            if(bestX==null)return new(digest,ops.ToArray(),pivots,"Infeasible",null,null,rank,groups.Length,work);
            for(int i=0;i<g.Length;i++)x[g[i]]=bestX[i];
        }
        return new(digest,ops.ToArray(),pivots,"Optimal",MatrixAdmission.Value(m,x),x,rank,groups.Length,work);
    }
    // Independent proof replay: exact reversible operations, independent graph and mixed-radix enumeration.
    internal static void Verify(IntegralMatrix m,AffineProof p){
        MatrixAdmission.Check(m);if(!Envelope(m)||p.Digest!=MatrixAdmission.Digest(m)||p.Ops.Length>MaxOps)throw new Exception("binding");
        int n=m.N;var eq=m.Rows.Where(r=>r.L==r.U).ToArray();int e=eq.Length;
        var a=new BigInteger[e,n+1];
        for(int i=0;i<e;i++){for(int k=0;k<eq[i].Index.Length;k++)a[i,eq[i].Index[k]]=eq[i].Coeff[k];a[i,n]=eq[i].L;}
        foreach(var op in p.Ops){
            if(op.Target<0||op.Target>=e||op.Source<0||op.Source>=e||op.Target==op.Source||op.A==0||op.Divide<=0||BigInteger.Abs(op.A)>Limit||BigInteger.Abs(op.B)>Limit||op.Divide>Limit)throw new Exception("row op");
            for(int k=0;k<=n;k++){
                var z=op.A*a[op.Target,k]+op.B*a[op.Source,k];var q=BigInteger.DivRem(z,op.Divide,out var rem);
                if(rem!=0||BigInteger.Abs(q)>Limit)throw new Exception("division/range");a[op.Target,k]=q;
            }
        }
        if(p.Pivots.Length!=e)throw new Exception("pivot length");
        var pivots=new HashSet<int>();bool contradiction=false;
        for(int i=0;i<e;i++){
            int k=p.Pivots[i];
            if(k==-1){for(int j=0;j<n;j++)if(a[i,j]!=0)throw new Exception("nonzero unpivoted");if(a[i,n]!=0)contradiction=true;continue;}
            if(k<0||k>=n||!pivots.Add(k)||a[i,k]==0)throw new Exception("pivot");
            for(int j=0;j<e;j++)if(j!=i&&a[j,k]!=0)throw new Exception("pivot isolation");
        }
        if(p.Rank!=pivots.Count)throw new Exception("rank");
        var side=m.Rows.Where(r=>r.L!=r.U).ToArray();
        contradiction|=side.Any(r=>r.Index.Length==0&&(r.L>0||r.U<0));
        void Infeasible(int g,int work){if(p.Status!="Infeasible"||p.X!=null||p.Value!=null||p.Groups!=g||p.Work!=work)throw new Exception("infeasible binding");}
        if(contradiction){Infeasible(0,0);return;}
        var graph=Enumerable.Range(0,n).Select(_=>new List<int>()).ToArray();
        void Edges(int[] ix){for(int k=1;k<ix.Length;k++){graph[ix[0]].Add(ix[k]);graph[ix[k]].Add(ix[0]);}}
        for(int i=0;i<e;i++)Edges(Enumerable.Range(0,n).Where(k=>a[i,k]!=0).ToArray());
        foreach(var r in side)Edges(r.Index);
        var groups=new List<int[]>();var seen=new bool[n];
        for(int k=0;k<n;k++)if(!seen[k]){
            var q=new Queue<int>();var g=new List<int>();q.Enqueue(k);seen[k]=true;
            while(q.Count>0){int j=q.Dequeue();g.Add(j);foreach(int h in graph[j])if(!seen[h]){seen[h]=true;q.Enqueue(h);}}
            groups.Add(g.ToArray());
        }
        int total=0;var sizes=new List<int>();
        foreach(var g in groups){int size=1;foreach(int k in g.Where(k=>!pivots.Contains(k))){long w=m.Upper[k]-m.Lower[k]+1;if(w>MaxWork/size)throw new Exception("work");size*=checked((int)w);}total+=size;if(total>MaxWork)throw new Exception("work");sizes.Add(size);}
        if(p.Groups!=groups.Count||p.Work!=total)throw new Exception("work binding");
        BigInteger optimum=m.Offset;var x=new long[n];
        for(int c=0;c<groups.Count;c++){
            var g=groups[c];var membership=g.ToHashSet();var free=g.Where(k=>!pivots.Contains(k)).ToArray();BigInteger? best=null;
            for(int h=0;h<sizes[c];h++){
                int code=h;
                foreach(int k in free){int w=checked((int)(m.Upper[k]-m.Lower[k]+1));x[k]=m.Lower[k]+code%w;code/=w;}
                bool ok=true;
                for(int i=0;i<e&&ok;i++){
                    int k=p.Pivots[i];if(!membership.Contains(k))continue;
                    BigInteger v=a[i,n];foreach(int j in free)v-=a[i,j]*x[j];
                    v=BigInteger.DivRem(v,a[i,k],out var rem);if(rem!=0||v<m.Lower[k]||v>m.Upper[k])ok=false;else x[k]=(long)v;
                }
                if(!ok)continue;
                foreach(var r in side){
                    if(r.Index.Length==0||!membership.Contains(r.Index[0]))continue;BigInteger v=0;
                    for(int j=0;j<r.Index.Length;j++)v+=(BigInteger)r.Coeff[j]*x[r.Index[j]];
                    if(v<r.L||v>r.U){ok=false;break;}
                }
                if(!ok)continue;BigInteger cost=0;foreach(int k in g)cost+=(BigInteger)m.Cost[k]*x[k];
                if(best==null||(m.Sense=="min"?cost<best:cost>best))best=cost;
            }
            if(best==null){Infeasible(groups.Count,total);return;}optimum+=best.Value;
        }
        if(p.Status!="Optimal"||p.X==null||p.Value==null||MatrixAdmission.Value(m,p.X)!=p.Value||optimum!=p.Value)throw new Exception("optimum");
    }
}
