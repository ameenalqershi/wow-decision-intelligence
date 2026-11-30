using System.Numerics;
using WowDi.Research.Sparse;

namespace IndustrialGeneralMath;

// Canonical, bounded exact rational. Small representations store signed numerator and
// positive denominator in Int64; intermediates use checked Int64 or Int128.
// The wide representation uses the separately maintained normalized BigInteger Q.
internal readonly struct AdaptiveRational : IEquatable<AdaptiveRational>, IComparable<AdaptiveRational>
{
    private readonly long n, d;
    private readonly Q wide;
    private readonly bool isWide;
    private AdaptiveRational(long numerator,long denominator) { n=numerator;d=denominator;wide=default;isWide=false; }
    private AdaptiveRational(Q q) {n=0;d=0;wide=q;isWide=true;}
    private long D64=>d==0?1:d;
    public bool IsWide=>isWide;
    public Q Exact=>isWide?wide:Q.Of(n,D64);
    public BigInteger Numerator=>isWide?wide.N:n;
    public BigInteger Denominator=>isWide?wide.D:D64;
    public int Sign=>isWide?wide.Sign:Math.Sign(n);
    public bool IsInteger=>isWide?wide.IsInteger:D64==1;
    public static AdaptiveRational Of(long n)=>new(n,1);
    public static AdaptiveRational Of(BigInteger n,BigInteger d)=>Pack(Q.Of(n,d));
    public static AdaptiveRational Parse(string token)=>Pack(ExactToken.Parse(token,true));
    private static AdaptiveRational Pack(Q q)=>q.N>=long.MinValue&&q.N<=long.MaxValue&&q.D<=long.MaxValue?new((long)q.N,(long)q.D):new(q);
    private static UInt128 Magnitude(Int128 x)=>x>=0?(UInt128)x:(UInt128)(-(x+1))+1;
    private static UInt128 Gcd(UInt128 a,UInt128 b){while(b!=0){var r=a%b;a=b;b=r;}return a;}
    private static ulong Gcd64(ulong a,ulong b){while(b!=0){var r=a%b;a=b;b=r;}return a;}
    private static AdaptiveRational Normalize(Int128 n,Int128 d)
    {
        if(d==0)throw new DivideByZeroException();
        if(n==0)return default;
        if(d<0){n=checked(-n);d=checked(-d);}
        if(n>=long.MinValue&&n<=long.MaxValue&&d<=long.MaxValue)
        {
            long a=(long)n,b=(long)d;
            ulong abs=a>=0?(ulong)a:(ulong)(-(a+1))+1;
            long g64=(long)Gcd64(abs,(ulong)b);
            return new(a/g64,b/g64);
        }
        var g=Gcd(Magnitude(n),(UInt128)d);
        n/=(Int128)g;d/=(Int128)g;
        if(n>=long.MinValue&&n<=long.MaxValue&&d<=long.MaxValue)return new((long)n,(long)d);
        return Of((BigInteger)n,(BigInteger)d);
    }
    public static AdaptiveRational operator +(AdaptiveRational a,AdaptiveRational b)=>Compute(a,b,0);
    public static AdaptiveRational operator -(AdaptiveRational a,AdaptiveRational b)=>Compute(a,b,1);
    public static AdaptiveRational operator *(AdaptiveRational a,AdaptiveRational b)=>Compute(a,b,2);
    public static AdaptiveRational operator /(AdaptiveRational a,AdaptiveRational b)=>Compute(a,b,3);
    private static AdaptiveRational Compute(AdaptiveRational a,AdaptiveRational b,int op)
    {
        if(op==3&&b.Sign==0)throw new DivideByZeroException();
        if(!a.isWide&&!b.isWide)
        {
            if(a.D64==1&&b.D64==1&&op!=3)
            {
                try{return Of(op switch{0=>checked(a.n+b.n),1=>checked(a.n-b.n),_=>checked(a.n*b.n)});}
                catch(OverflowException){}
            }
            try
            {
                Int128 an=a.n,ad=a.D64,bn=b.n,bd=b.D64;
                return op switch{
                    0=>Normalize(checked(an*bd+bn*ad),ad*bd),
                    1=>Normalize(checked(an*bd-bn*ad),ad*bd),
                    2=>Normalize(an*bn,ad*bd),
                    _=>Normalize(an*bd,ad*bn)};
            }
            catch(OverflowException){} // Recompute from original operands, never from truncated intermediates.
        }
        var x=a.Exact;var y=b.Exact;
        return Pack(op switch{0=>x+y,1=>x-y,2=>x*y,_=>x/y});
    }
    public int CompareTo(AdaptiveRational b)=>!isWide&&!b.isWide?
        ((Int128)n*b.D64).CompareTo((Int128)b.n*D64):Exact.CompareTo(b.Exact);
    public bool Equals(AdaptiveRational b)=>CompareTo(b)==0;
    public override bool Equals(object? obj)=>obj is AdaptiveRational b&&Equals(b);
    public override int GetHashCode()=>HashCode.Combine(Numerator,Denominator);
    public override string ToString()=>Exact.ToString();
}
