internal record AffinePackedProof(string Digest,byte[] Transcript,int[] Pivots,AffineProof Inner);
internal static class MatrixAffinePacked
{
    private const int MaxBytes=2*1024*1024;
    private const long Limit=1L<<50;
    private static void Put(List<byte> b,ulong v){while(v>=128){b.Add((byte)((v&127)|128));v>>=7;}b.Add((byte)v);}
    private static ulong Signed(long v){
        if(v < -Limit||v>Limit)throw new ArgumentException("coefficient");
        return (ulong)((v<<1)^(v>>63));
    }
    internal static AffinePackedProof Pack(AffineSideProof p){
        var bytes=new List<byte>{1};
        void Count(int n){if(n>MatrixAffine.MaxOps)throw new ArgumentException("count");Put(bytes,(ulong)n);}
        void Index(int i){if(i<0||i>=128)throw new ArgumentException("index");Put(bytes,(ulong)i);}
        void Op(int a,int b,long x,long y,long d){Index(a);Index(b);Put(bytes,Signed(x));Put(bytes,Signed(y));Put(bytes,Signed(d));}
        Count(p.Equalities.Length);foreach(var op in p.Equalities)Op(op.Target,op.Source,op.A,op.B,op.Divide);
        Count(p.Sides.Length);foreach(var op in p.Sides)Op(op.Row,op.Eq,op.A,op.B,op.D);
        Count(p.Inner.Ops.Length);foreach(var op in p.Inner.Ops)Op(op.Target,op.Source,op.A,op.B,op.Divide);
        if(bytes.Count>MaxBytes)throw new ArgumentException("bytes");
        return new(p.Digest,bytes.ToArray(),p.Pivots,p.Inner with{Ops=[]});
    }
    internal static AffineCompactProof Decode(AffinePackedProof p){
        byte[] b=p.Transcript;
        if(b.Length<4||b.Length>MaxBytes||b[0]!=1||p.Inner.Ops.Length!=0)throw new Exception("packed header");
        int at=1;
        ulong Get(){
            ulong v=0;
            for(int k=0;k<8;k++){
                if(at>=b.Length)throw new Exception("truncated");byte c=b[at++];
                v|=(ulong)(c&127)<<(7*k);
                if((c&128)==0){if(k>0&&(c&127)==0)throw new Exception("noncanonical");return v;}
            }
            throw new Exception("varint length");
        }
        int Count(){ulong n=Get();if(n>(ulong)MatrixAffine.MaxOps||n>(ulong)(b.Length-at)/5)throw new Exception("count");return (int)n;}
        int Index(){ulong i=Get();if(i>=128)throw new Exception("index");return (int)i;}
        long S(){ulong u=Get();if(u>(ulong)(Limit*2))throw new Exception("coefficient");return (long)(u>>1)^-(long)(u&1);}
        AffineOp[] Eq(){var a=new AffineOp[Count()];for(int i=0;i<a.Length;i++)a[i]=new(Index(),Index(),S(),S(),S());return a;}
        var eq=Eq();var side=new AffineSideOp[Count()];
        for(int i=0;i<side.Length;i++)side[i]=new(Index(),Index(),S(),S(),S());
        var inner=Eq();if(at!=b.Length)throw new Exception("trailing");
        return new(p.Digest,eq,p.Pivots,side,p.Inner with{Ops=inner});
    }
    internal static void Verify(IntegralMatrix m,AffinePackedProof p)=>MatrixAffineCompact.Verify(m,Decode(p));
}
