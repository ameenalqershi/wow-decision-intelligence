using System.Numerics;
internal static class MatrixPairConflict
{
    private const long Limit=(1L<<51)+1;
    private record Row(int Id,int[] Index,long[] Coeff,long Rhs);
    internal static DivisibilityConflict? Produce(IntegralMatrix m){
        MatrixAdmission.Check(m);if(m.N>128||m.Rows.Length>128)return null;
        var rows=new List<Row>();int id=0;
        foreach(var r in m.Rows.Where(r=>r.L==r.U)){
            Int128 b=r.L;var entries=new List<(int I,long A)>();
            for(int k=0;k<r.Index.Length;k++){
                int j=r.Index[k];if(m.Lower[j]==m.Upper[j])b-=(Int128)r.Coeff[k]*m.Lower[j];else entries.Add((j,r.Coeff[k]));
            }
            entries.Sort((a,b)=>a.I.CompareTo(b.I));var row=new Row(id++,entries.Select(x=>x.I).ToArray(),entries.Select(x=>x.A).ToArray(),checked((long)b));
            rows.Add(row);
            BigInteger g=0;foreach(long a in row.Coeff)g=BigInteger.GreatestCommonDivisor(g,a);
            var p=Make(g,row.Rhs,[row.Id],[BigInteger.One]);if(p!=null)return p;
        }
        DivisibilityConflict? Make(BigInteger g,BigInteger b,int[] ids,BigInteger[] weights){
            g=BigInteger.Abs(g);
            if(g==0){if(b==0)return null;g=BigInteger.Abs(b)+1;if(g>Limit){g=0;foreach(int q in new[]{2,3,5,7,11,13,17,19,23,29,31,37})if(b%q!=0){g=q;break;}}}
            if(g<2||g>Limit||b%g==0)return null;
            var terms=ids.Select((i,k)=>(i,w:(long)((weights[k]%g+g)%g))).Where(x=>x.w!=0).OrderBy(x=>x.i).ToArray();
            if(terms.Length==0)return null;
            return new(MatrixAdmission.Digest(m),(long)g,terms.Select(x=>x.i).ToArray(),terms.Select(x=>x.w).ToArray());
        }
        int probes=0;
        foreach(var group in rows.Where(r=>r.Index.Length>0).GroupBy(r=>string.Join(",",r.Index),StringComparer.Ordinal)){
            var a=group.ToArray();
            for(int i=0;i<a.Length;i++)for(int j=i+1;j<a.Length;j++){
                if(++probes>256)return null;
                var x=a[i];var y=a[j];
                if(!x.Index.SequenceEqual(y.Index))throw new Exception("support identity");
                BigInteger d=BigInteger.GreatestCommonDivisor(x.Coeff[0],y.Coeff[0]);
                BigInteger u=(BigInteger)y.Coeff[0]/d,v=-(BigInteger)x.Coeff[0]/d,g=0;
                for(int k=1;k<x.Coeff.Length;k++){g=BigInteger.GreatestCommonDivisor(g,u*x.Coeff[k]+v*y.Coeff[k]);if(g==1)break;}
                if(g==1)continue;
                var p=Make(g,u*x.Rhs+v*y.Rhs,[x.Id,y.Id],[u,v]);if(p!=null)return p;
            }
        }
        return null;
    }
}
