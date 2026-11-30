using System.Numerics;
using System.IO.Compression;
using System.Text.Json;
using System.Security.Cryptography;
using WowDi.Research.Decomposition;
if(args.Length==2&&args[0]=="--source"){int products=int.Parse(args[1]);if(products<1||products>60000)throw new ArgumentException("profile");Console.WriteLine(SourceIdentity.Hash(LotSizingData.Generate(products,20,2,42),42));return;}
string path=args[0];
if(new FileInfo(path).Length>16384)throw new FormatException("certificate too large");
using var doc=JsonDocument.Parse(File.ReadAllBytes(path));
var e=doc.RootElement;
if(e.EnumerateObject().Count()!=7||e.EnumerateObject().Select(x=>x.Name).Distinct(StringComparer.Ordinal).Count()!=7)throw new FormatException("unexpected certificate fields");
int p=e.GetProperty("p").GetInt32(),t=e.GetProperty("t").GetInt32(),r=e.GetProperty("r").GetInt32();
int seed=e.GetProperty("seed").GetInt32();
if(p<1||p>60000||t!=20||r!=2||seed!=42)throw new ArgumentException("unsupported profile");
long den=e.GetProperty("den").GetInt64();
var flat=e.GetProperty("multipliers").EnumerateArray().Select(x=>x.GetInt64()).ToArray();
if(flat.Length!=r*t)throw new FormatException("multiplier length");
var lambda=new long[r,t];for(int i=0;i<flat.Length;i++)lambda[i/t,i%t]=flat[i];
var m=LotSizingData.Generate(p,t,r,seed);
// Recompute exact bound without loading or invoking the producer.
BigInteger numerator=IndependentBound.Recompute(m,lambda,den);
if(numerator.ToString()!=e.GetProperty("numerator").GetString())throw new FormatException("bound mismatch");
var usage=new BigInteger[r,t];BigInteger objective=0;
using var raw=File.OpenRead(path+".plan.gz");using var gzip=new GZipStream(raw,CompressionMode.Decompress);
var flags=new byte[t];
for(int i=0;i<p;i++)
{
    gzip.ReadExactly(flags);
    if(flags.Any(x=>x>1))throw new FormatException("invalid plan flag");
    BigInteger stock=0;
    for(int j=0;j<t;j++)
    {
        BigInteger x=0;
        if(flags[j]==1)
            for(int k=j;k<t&&(k==j||flags[k]==0);k++)x+=m.D[i,k];
        int y=x>0?1:0;
        stock+=x-m.D[i,j];
        if(x>LotSizingData.M||stock<0)throw new FormatException("production/inventory infeasible");
        objective+=x*m.Unit[i,j]+stock*m.Hold[i,j]+y*m.Setup[i,j];
        for(int k=0;k<r;k++)usage[k,j]+=x*m.A[i,k]+y*m.B[i,k];
    }
}
if(gzip.ReadByte()!=-1)throw new FormatException("extra plan flags");
for(int k=0;k<r;k++)for(int j=0;j<t;j++)if(usage[k,j]>m.Cap[k,j])throw new FormatException("capacity infeasible");
BigInteger lower=BigInteger.DivRem(numerator,den,out var rem);if(rem>0)lower++;
if(lower>objective)throw new FormatException("bound contradiction");
string sourceHash=SourceIdentity.Hash(m,seed);
if(args.Length!=2||!string.Equals(sourceHash,args[1],StringComparison.OrdinalIgnoreCase))throw new FormatException("source identity mismatch");
Console.WriteLine(JsonSerializer.Serialize(new {p,t,r,seed,sourceHash,objective=objective.ToString(),lower=lower.ToString(),absoluteGap=(objective-lower).ToString(),status=lower==objective?"ProvenOptimal":"CertifiedGap",producerInvoked=false}));
