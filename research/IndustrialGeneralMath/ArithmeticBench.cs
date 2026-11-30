using System.Diagnostics;
using System.Numerics;
using System.Text.Json;
using WowDi.Research.Sparse;
namespace IndustrialGeneralMath;
internal static class ArithmeticBench
{
    internal static void Run()
    {
        const int count=200000;
        foreach(var profile in new[]{"integer","small-fraction","wide"})
        {
            var rng=new Random(8764);
            var a=new Q[2048];var b=new Q[2048];
            for(int i=0;i<a.Length;i++)
            {
                long n=rng.NextInt64(-1000000,1000000),m=rng.NextInt64(1,1000000);
                long d=profile=="integer"?1:rng.Next(1,10000),e=profile=="integer"?1:rng.Next(1,10000);
                a[i]=Q.Of(profile=="wide"?(BigInteger)n<<200:n,d);
                b[i]=Q.Of(profile=="wide"?(BigInteger)m<<150:m,e);
            }
            var aa=a.Select(q=>AdaptiveRational.Of(q.N,q.D)).ToArray();
            var bb=b.Select(q=>AdaptiveRational.Of(q.N,q.D)).ToArray();
            int RunQ(int n){int h=0;for(int j=0;j<n;j++){int k=j&2047;var x=(j&1)==0?a[k]+b[k]:a[k]*b[k];h=unchecked(h*31+x.GetHashCode());}return h;}
            int RunAdaptive(int n){int h=0;for(int j=0;j<n;j++){int k=j&2047;var x=(j&1)==0?aa[k]+bb[k]:aa[k]*bb[k];h=unchecked(h*31+x.GetHashCode());}return h;}
            if(RunQ(10000)!=RunAdaptive(10000))throw new Exception("warmup checksum");
            for(int trial=0;trial<7;trial++)
            {
                int qsum=0,asum=0;
                for(int order=0;order<2;order++)
                {
                    bool adaptive=(trial+order)%2==1;
                    long alloc=GC.GetAllocatedBytesForCurrentThread();
                    long start=Stopwatch.GetTimestamp();
                    int hash=adaptive?RunAdaptive(count):RunQ(count);
                    double ms=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                    long bytes=GC.GetAllocatedBytesForCurrentThread()-alloc;
                    if(adaptive)asum=hash;else qsum=hash;
                    Console.WriteLine(JsonSerializer.Serialize(new {profile,trial,order,implementation=adaptive?"adaptive":"Q",operations=count,milliseconds=ms,allocatedBytes=bytes,checksum=hash}));
                }
                if(qsum!=asum)throw new Exception("benchmark checksum");
            }
        }
    }
}
