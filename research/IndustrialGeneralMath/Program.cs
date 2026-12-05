using System.Text.Json;
using System.Numerics;
using IndustrialGeneralMath;
using WowDi.Research.Sparse;
if(args.Length>0)
    // Dispatch below keeps the verifier independent from native solver packages.
{
    if(args[0]=="--bench"&&args.Length==1){ArithmeticBench.Run();return;}
    if(args[0]=="--identity"&&args.Length==2)
    {
        try {var src=StrictMps.Read(args[1]);Console.WriteLine(src.SourceSha256+" "+src.SemanticSha256);}
        catch(Exception e)when(e is FormatException or NotSupportedException or IOException or UnauthorizedAccessException or ArithmeticException or ArgumentException)
        {Console.Error.WriteLine("source refused: "+e.GetType().Name);Environment.ExitCode=2;}
        return;
    }
    if(args[0]=="--verify"&&args.Length==5){var receipt=SourceCertificate.Check(args[1],args[2],args[3],File.ReadAllText(args[4]));Console.WriteLine(JsonSerializer.Serialize(new {status=receipt.Status.ToString(),objective=receipt.Objective?.ToString(),bound=receipt.Bound?.ToString(),reason=receipt.Reason}));Environment.ExitCode=receipt.Status==Verdict.Rejected?1:0;return;}
    throw new ArgumentException("unsupported command");
}
var rng=new Random(20261130);
int cases=0;
void Eq(AdaptiveRational a,BigInteger n,BigInteger d)
{
    if(d==0||a.Numerator*d!=n*a.Denominator||a.Denominator<=0||
        BigInteger.GreatestCommonDivisor(BigInteger.Abs(a.Numerator),a.Denominator)!=1)
        throw new Exception("rational mismatch");
    cases++;
}
var edges=new long[]{long.MinValue,long.MinValue+1,-1000000000,-1,0,1,2,1000000000,long.MaxValue-1,long.MaxValue};
foreach(var n in edges)foreach(var m in edges)foreach(var d in new long[]{1,2,long.MaxValue})foreach(var e in new long[]{1,3,long.MaxValue})
{
    var x=AdaptiveRational.Of(n,d);var y=AdaptiveRational.Of(m,e);
    Eq(x+y,(BigInteger)n*e+(BigInteger)m*d,(BigInteger)d*e);
    Eq(x-y,(BigInteger)n*e-(BigInteger)m*d,(BigInteger)d*e);
    Eq(x*y,(BigInteger)n*m,(BigInteger)d*e);
    if(m!=0)Eq(x/y,(BigInteger)n*e,(BigInteger)d*m);
    if(Math.Sign(x.CompareTo(y))!=((BigInteger)n*e).CompareTo((BigInteger)m*d))throw new Exception("compare");
}
for(int i=0;i<30000;i++)
{
    long n=rng.NextInt64(long.MinValue,long.MaxValue),m=rng.NextInt64(long.MinValue,long.MaxValue);
    long d=rng.NextInt64(1,long.MaxValue),e=rng.NextInt64(1,long.MaxValue);
    BigInteger a=n,b=m,c=d,f=e;
    if(i%3==0){a<<=200;c<<=80;b<<=110;}
    var x=AdaptiveRational.Of(a,c);var y=AdaptiveRational.Of(b,f);
    Eq(x+y,a*f+b*c,c*f);Eq(x-y,a*f-b*c,c*f);Eq(x*y,a*b,c*f);
    if(b!=0)Eq(x/y,a*f,c*b);
    if(Math.Sign(x.CompareTo(y))!=(a*f).CompareTo(b*c))throw new Exception("compare");
}
Eq(default,0,1);
var w=AdaptiveRational.Of(BigInteger.One<<4000,1);
if(!w.IsWide)throw new Exception("promotion");
Eq(w/w,1,1);
if((w/w).IsWide)throw new Exception("demotion");
bool rejected=false;try{_=w*w;}catch(OverflowException){rejected=true;}if(!rejected)throw new Exception("limit");
rejected=false;try{_=w/default(AdaptiveRational);}catch(DivideByZeroException){rejected=true;}if(!rejected)throw new Exception("zero denominator");
Eq(AdaptiveRational.Parse("-1.25e-3"),-1,800);
Console.WriteLine($"adaptive_exact_checks={cases}; PASS");
LinearTests.Run();
MpsTests.Run();
CertificateTests.Run();
NumericTests.Run();
