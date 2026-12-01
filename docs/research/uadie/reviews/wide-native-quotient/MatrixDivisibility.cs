using System.Numerics;
internal record DivisibilityConflict(string Digest,long Modulus,int[] Rows,long[] Weights);
internal static class MatrixDivisibility
{
    private static long Gcd(long a,long b){a=Math.Abs(a);b=Math.Abs(b);while(b!=0)(a,b)=(b,a%b);return a;}
    private static int Mod(long x,int m)=>(int)((x%m+m)%m);
    private static readonly int[] Powers=[256,243,125,49,121,169,17,19];
    internal static DivisibilityConflict? Produce(IntegralMatrix m,bool extended=true){
        MatrixAdmission.Check(m);if(m.N>128||m.Rows.Length>128)return null;
        var rows=m.Rows.Where(r=>r.L==r.U).ToArray();int n=m.N,e=rows.Length;
        if(e==0)return null;
        var rhs=new long[e];var a=new long[e,n];
        for(int i=0;i<e;i++){
            var r=rows[i];Int128 b=r.L;long g=0;
            for(int k=0;k<r.Index.Length;k++){
                int j=r.Index[k];long c=r.Coeff[k];
                if(m.Lower[j]==m.Upper[j])b-=(Int128)c*m.Lower[j];else{a[i,j]=c;g=Gcd(g,c);}
            }
            rhs[i]=checked((long)b);
            if(g==0&&b!=0)return new(MatrixAdmission.Digest(m),Math.Abs(rhs[i])+1,[i],[1]);
            if(g>1&&b%g!=0)return new(MatrixAdmission.Digest(m),g,[i],[1]);
        }
        var prior=MatrixModular.Produce(m);
        if(prior!=null){var ix=Enumerable.Range(0,e).Where(i=>prior.Weights[i]!=0).ToArray();return new(prior.Digest,prior.Modulus,ix,ix.Select(i=>(long)prior.Weights[i]).ToArray());}
        if(!extended)return null;
        foreach(int mod in Powers){
            int[,] z=new int[e,n+1+e];
            for(int i=0;i<e;i++){for(int j=0;j<n;j++)z[i,j]=Mod(a[i,j],mod);z[i,n]=Mod(rhs[i],mod);z[i,n+1+i]=1;}
            var used=new bool[n];
            for(int rank=0;rank<e;rank++){
                // In a prime-power ring, minimum gcd pivot divides every remaining entry.
                int row=-1,col=-1,g=mod;
                for(int i=rank;i<e;i++){
                    long d=mod;for(int j=0;j<n;j++)d=Gcd(d,z[i,j]);
                    if(z[i,n]%d!=0){
                        var ix=Enumerable.Range(0,e).Where(k=>z[i,n+1+k]%d!=0).ToArray();
                        return new(MatrixAdmission.Digest(m),d,ix,ix.Select(k=>(long)z[i,n+1+k]%d).ToArray());
                    }
                    for(int j=0;j<n;j++){if(used[j]||z[i,j]==0)continue;int v=(int)Gcd(z[i,j],mod);if(v<g){g=v;row=i;col=j;}}
                }
                if(row<0)break;
                if(row!=rank)for(int j=0;j<z.GetLength(1);j++)(z[row,j],z[rank,j])=(z[rank,j],z[row,j]);
                used[col]=true;int q=mod/g,pivot=z[rank,col]/g,inv=1;
                while(pivot*inv%q!=1)inv++;
                for(int i=rank+1;i<e;i++){
                    if(z[i,col]%g!=0)throw new Exception("pivot invariant");
                    int factor=(z[i,col]/g)*inv%q;
                    if(factor==0)continue;
                    for(int j=0;j<z.GetLength(1);j++)z[i,j]=Mod(z[i,j]-(long)factor*z[rank,j],mod);
                }
            }
        }
        return null;
    }
    internal static void Verify(IntegralMatrix m,DivisibilityConflict p){
        MatrixAdmission.Check(m);
        if(m.N>128||m.Rows.Length>128||p.Digest!=MatrixAdmission.Digest(m)||p.Modulus<2||p.Modulus>(1L<<51)+1)throw new Exception("binding");
        var eq=m.Rows.Where(r=>r.L==r.U).ToArray();
        if(p.Rows.Length<1||p.Rows.Length!=p.Weights.Length||p.Rows.Length>eq.Length)throw new Exception("shape");
        var sum=new BigInteger[m.N];BigInteger rhs=0;int prev=-1;
        for(int k=0;k<p.Rows.Length;k++){
            int i=p.Rows[k];long w=p.Weights[k];if(i<=prev||i>=eq.Length||w<=0||w>=p.Modulus)throw new Exception("weight");
            prev=i;var r=eq[i];rhs+=(BigInteger)w*r.L;
            for(int j=0;j<r.Index.Length;j++)sum[r.Index[j]]+=(BigInteger)w*r.Coeff[j];
        }
        for(int j=0;j<m.N;j++){if(m.Lower[j]==m.Upper[j])rhs-=sum[j]*m.Lower[j];else if(sum[j]%p.Modulus!=0)throw new Exception("free residue");}
        if(rhs%p.Modulus==0)throw new Exception("no contradiction");
    }
}
