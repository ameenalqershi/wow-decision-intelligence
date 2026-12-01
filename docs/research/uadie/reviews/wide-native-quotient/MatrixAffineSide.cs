using System.Numerics;
internal record AffineSideOp(int Row,int Eq,long A,long B,long D);
internal record AffineSideProof(string Digest,AffineOp[] Equalities,int[] Pivots,AffineSideOp[] Sides,IntegralMatrix Reduced,AffineProof Inner);
internal static class MatrixAffineSide
{
    private const long Limit=1L<<50;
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
                var v=new BigInteger[n];BigInteger lo=(BigInteger)c*l+(BigInteger)b*eq[i][n],hi=(BigInteger)c*u+(BigInteger)b*eq[i][n];
                BigInteger g=BigInteger.GreatestCommonDivisor(BigInteger.Abs(lo),BigInteger.Abs(hi));
                for(int j=0;j<n;j++){v[j]=(BigInteger)c*a[j]+(BigInteger)b*eq[i][j];g=BigInteger.GreatestCommonDivisor(g,BigInteger.Abs(v[j]));}
                if(g==0||g>Limit)g=1;
                lo/=g;hi/=g;if(BigInteger.Abs(lo)>Limit||BigInteger.Abs(hi)>Limit)return null;
                l=(long)lo;u=(long)hi;
                for(int j=0;j<n;j++){v[j]/=g;if(BigInteger.Abs(v[j])>Limit)return null;a[j]=(long)v[j];}
                sops.Add(new(h,i,c,b,(long)g));if(sops.Count>MaxOps)return null;
            }
            var ix=Enumerable.Range(0,n).Where(i=>a[i]!=0).ToArray();transformed.Add(new(ix,ix.Select(i=>a[i]).ToArray(),l,u));
        }
        var rows=eq.Select(a=>{var ix=Enumerable.Range(0,n).Where(i=>a[i]!=0).ToArray();return new WeightedRow(ix,ix.Select(i=>a[i]).ToArray(),a[n],a[n]);}).Concat(transformed).ToArray();
        var reduced=m with{Rows=rows};
        try{MatrixAdmission.Check(reduced);}catch(Exception ex)when(ex is ArgumentException or OverflowException){return null;}
        var inner=MatrixAffine.Produce(reduced,gate);if(inner==null)return null;
        return new(MatrixAdmission.Digest(m),ops,pivots,sops.ToArray(),reduced,inner);
    }
    internal static void Verify(IntegralMatrix m,AffineSideProof p){
        MatrixAdmission.Check(m);if(!MatrixAffine.Envelope(m)||p.Digest!=MatrixAdmission.Digest(m)||p.Equalities.Length>MaxOps||p.Sides.Length>MaxOps)throw new Exception("binding");
        int n=m.N;var oldEq=m.Rows.Where(r=>r.L==r.U).ToArray();var oldSide=m.Rows.Where(r=>r.L!=r.U).ToArray();
        var eq=new BigInteger[oldEq.Length,n+1];var side=new BigInteger[oldSide.Length,n+2];
        for(int i=0;i<oldEq.Length;i++){var r=oldEq[i];for(int j=0;j<r.Index.Length;j++)eq[i,r.Index[j]]=r.Coeff[j];eq[i,n]=r.L;}
        for(int i=0;i<oldSide.Length;i++){var r=oldSide[i];for(int j=0;j<r.Index.Length;j++)side[i,r.Index[j]]=r.Coeff[j];side[i,n]=r.L;side[i,n+1]=r.U;}
        static BigInteger Divide(BigInteger x,long d){var q=BigInteger.DivRem(x,d,out var rem);if(rem!=0||BigInteger.Abs(q)>Limit)throw new Exception("exact range");return q;}
        static bool Coeff(long x)=>BigInteger.Abs(x)<=Limit;
        foreach(var op in p.Equalities){
            if(op.Target<0||op.Target>=oldEq.Length||op.Source<0||op.Source>=oldEq.Length||op.Source==op.Target||op.A==0||op.Divide<=0||!Coeff(op.A)||!Coeff(op.B)||!Coeff(op.Divide))throw new Exception("eq op");
            for(int j=0;j<=n;j++)eq[op.Target,j]=Divide(op.A*eq[op.Target,j]+op.B*eq[op.Source,j],op.Divide);
        }
        if(p.Pivots.Length!=oldEq.Length)throw new Exception("pivot count");
        var used=new HashSet<int>();
        for(int i=0;i<oldEq.Length;i++){
            int k=p.Pivots[i];if(k==-1){for(int j=0;j<n;j++)if(eq[i,j]!=0)throw new Exception("unpivoted");continue;}
            if(k<0||k>=n||!used.Add(k)||eq[i,k]==0)throw new Exception("pivot");
            for(int j=0;j<oldEq.Length;j++)if(j!=i&&eq[j,k]!=0)throw new Exception("isolation");
        }
        foreach(var op in p.Sides){
            if(op.Row<0||op.Row>=oldSide.Length||op.Eq<0||op.Eq>=oldEq.Length||op.A<=0||op.D<=0||!Coeff(op.A)||!Coeff(op.B)||!Coeff(op.D))throw new Exception("side op");
            for(int j=0;j<n+2;j++)side[op.Row,j]=Divide(op.A*side[op.Row,j]+op.B*eq[op.Eq,Math.Min(j,n)],op.D);
        }
        var q=p.Reduced;MatrixAdmission.Check(q);
        if(q.N!=n||q.Sense!=m.Sense||q.Offset!=m.Offset||!q.Lower.SequenceEqual(m.Lower)||!q.Upper.SequenceEqual(m.Upper)||!q.Cost.SequenceEqual(m.Cost)||q.Rows.Length!=oldEq.Length+oldSide.Length)throw new Exception("projection");
        for(int i=0;i<q.Rows.Length;i++){
            var row=q.Rows[i];bool isEq=i<oldEq.Length;int k=isEq?i:i-oldEq.Length;
            BigInteger Get(int j)=>isEq?eq[k,j]:side[k,j];
            var map=row.Index.Select((j,h)=>(j,v:row.Coeff[h])).ToDictionary(x=>x.j,x=>x.v);
            for(int j=0;j<n;j++)if(Get(j)!=map.GetValueOrDefault(j))throw new Exception("coefficient");
            if(Get(n)!=row.L||(isEq?Get(n):Get(n+1))!=row.U)throw new Exception("bounds");
        }
        MatrixAffine.Verify(q,p.Inner);
        if(p.Inner.X!=null&&MatrixAdmission.Value(m,p.Inner.X)!=p.Inner.Value)throw new Exception("original witness");
    }
}
