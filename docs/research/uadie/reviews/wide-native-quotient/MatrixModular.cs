using System.Numerics;
internal record ModularConflict(string Digest,int Modulus,int[] Weights);
internal static class MatrixModular
{
    internal static readonly int[] Primes=[2,3,5,7,11,13];
    private static int Mod(long x,int p)=>(int)((x%p+p)%p);
    internal static ModularConflict? Produce(IntegralMatrix m){
        MatrixAdmission.Check(m);
        if(m.N>128||m.Rows.Length>128)return null;
        var rows=m.Rows.Where(r=>r.L==r.U).ToArray();int e=rows.Length,n=m.N;
        if(e==0)return null;
        foreach(int p in Primes){
            var a=new int[e,n+1+e];
            for(int i=0;i<e;i++){
                var row=rows[i];long rhs=row.L;
                for(int k=0;k<row.Index.Length;k++){
                    int j=row.Index[k];if(m.Lower[j]==m.Upper[j])rhs=Mod(rhs-Mod(row.Coeff[k],p)*Mod(m.Lower[j],p),p);else a[i,j]=Mod(row.Coeff[k],p);
                }
                a[i,n]=Mod(rhs,p);a[i,n+1+i]=1;
            }
            int rank=0;
            for(int j=0;j<n&&rank<e;j++){
                int k=rank;while(k<e&&a[k,j]==0)k++;
                if(k==e)continue;
                if(k!=rank)for(int l=0;l<a.GetLength(1);l++)(a[k,l],a[rank,l])=(a[rank,l],a[k,l]);
                int inv=1;while(a[rank,j]*inv%p!=1)inv++;
                for(int l=j;l<a.GetLength(1);l++)a[rank,l]=a[rank,l]*inv%p;
                for(int i=rank+1;i<e;i++){
                    int v=a[i,j];if(v==0)continue;
                    for(int l=j;l<a.GetLength(1);l++)a[i,l]=Mod(a[i,l]-v*a[rank,l],p);
                }
                rank++;
            }
            for(int i=rank;i<e;i++)if(a[i,n]!=0)
                return new(MatrixAdmission.Digest(m),p,Enumerable.Range(0,e).Select(k=>a[i,n+1+k]).ToArray());
        }
        return null;
    }
    internal static void Verify(IntegralMatrix m,ModularConflict c){
        MatrixAdmission.Check(m);
        if(m.N>128||m.Rows.Length>128||c.Digest!=MatrixAdmission.Digest(m)||c.Modulus is not(2 or 3 or 5 or 7 or 11 or 13))throw new Exception("modular binding");
        var rows=m.Rows.Where(r=>r.L==r.U).ToArray();
        if(c.Weights.Length!=rows.Length||c.Weights.Any(w=>w<0||w>=c.Modulus))throw new Exception("weights");
        var sum=new BigInteger[m.N];BigInteger rhs=0;
        for(int i=0;i<rows.Length;i++){
            var r=rows[i];rhs+=(BigInteger)c.Weights[i]*r.L;
            for(int k=0;k<r.Index.Length;k++)sum[r.Index[k]]+=(BigInteger)c.Weights[i]*r.Coeff[k];
        }
        for(int j=0;j<m.N;j++){
            if(m.Lower[j]==m.Upper[j])rhs-=sum[j]*m.Lower[j];
            else if(sum[j]%c.Modulus!=0)throw new Exception("nonzero residue");
        }
        if(rhs%c.Modulus==0)throw new Exception("no contradiction");
    }
}
