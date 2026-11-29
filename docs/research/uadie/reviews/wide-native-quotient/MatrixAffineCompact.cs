using System.Numerics;
internal record AffineCompactProof(string Digest,AffineOp[] Equalities,int[] Pivots,AffineSideOp[] Sides,AffineProof Inner);
internal static class MatrixAffineCompact
{
    private const long Limit=1L<<50;
    private const int MaxOps=MatrixAffine.MaxOps;
    internal static AffineCompactProof Pack(AffineSideProof p)=>new(p.Digest,p.Equalities,p.Pivots,p.Sides,p.Inner);
    internal static void Verify(IntegralMatrix m,AffineCompactProof p){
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
        var rows=new List<WeightedRow>();
        for(int i=0;i<oldEq.Length+oldSide.Length;i++){
            bool isEq=i<oldEq.Length;int k=isEq?i:i-oldEq.Length;
            BigInteger Get(int j)=>isEq?eq[k,j]:side[k,j];
            var ix=Enumerable.Range(0,n).Where(j=>Get(j)!=0).ToArray();
            rows.Add(new(ix,ix.Select(j=>checked((long)Get(j))).ToArray(),checked((long)Get(n)),checked((long)(isEq?Get(n):Get(n+1)))));
        }
        var q=m with{Rows=rows.ToArray()};MatrixAdmission.Check(q);
        MatrixAffine.Verify(q,p.Inner);
        if(p.Inner.X!=null&&MatrixAdmission.Value(m,p.Inner.X)!=p.Inner.Value)throw new Exception("original witness");
    }
}
