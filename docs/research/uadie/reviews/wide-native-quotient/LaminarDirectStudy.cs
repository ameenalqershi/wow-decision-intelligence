using System.Diagnostics;
using System.Text.Json;
internal static class LaminarDirectStudy
{
    internal static IntegralMatrix Model(string family,int seed,int rev,bool tiny=false){
        int n=tiny?8:256;var rng=new Random(seed);var rows=new List<WeightedRow>();
        void Add(int from,int size,int l,int u)=>rows.Add(new(Enumerable.Range(from,size).ToArray(),Enumerable.Repeat(1L,size).ToArray(),l,u));
        if(family=="deep"){
            for(int k=2;k<=n/2;k+=tiny?1:4)Add(0,k,k/4,k*3/4);
            Add(0,n,n/4,n*3/4);
        }else if(family=="forest"){
            for(int i=0;i<n/2;i+=n/8)Add(i,n/8,0,n/8);
            Add(0,n/2,1,n/2-1);
        }else{
            int leaf=n/8;
            for(int i=0;i<n;i+=leaf)Add(i,leaf,leaf/4,Math.Max(1,leaf/2));
            for(int i=0;i<n;i+=2*leaf)Add(i,2*leaf,leaf/2,leaf);
            Add(0,n,family=="infeasible"?n*3/4:n/4,n*3/4);
        }
        var cost=Enumerable.Range(0,n).Select(_=>(long)rng.Next(-40,41)).ToArray();cost[rev%n]+=rev;
        return new(n,new long[n],Enumerable.Repeat(1L,n).ToArray(),cost,seed%17-8,rev%2==0?"min":"max",rows.OrderBy(_=>rng.Next()).ToArray());
    }
    internal static void Run(){
        foreach(string family in new[]{"nested","deep","forest","infeasible"})
        for(int h=0;h<12;h++)for(int rev=0;rev<2;rev++){
            int seed=3390101+h;var m=Model(family,seed,rev);
            var results=new List<LaminarEvidence>();
            for(int a=0;a<2;a++){
                bool direct=(a+h+rev)%2==1;long start=Stopwatch.GetTimestamp(),alloc=GC.GetAllocatedBytesForCurrentThread();
                var e=(direct?LaminarDirect.Solve(m):LaminarReduction.Solve(m))??throw new Exception("admission");
                LaminarVerifier.Replay(e);var bytes=JsonSerializer.SerializeToUtf8Bytes(e,CertifiedQuotient.Json);
                long ticks=Stopwatch.GetTimestamp()-start;results.Add(e);
                Console.WriteLine(JsonSerializer.Serialize(new{family,seed,rev,arm=direct?"direct":"flow",digest=e.Digest,status=e.Status,value=e.Value,formal=true,ticks,frequency=Stopwatch.Frequency,bytes=GC.GetAllocatedBytesForCurrentThread()-alloc,evidenceBytes=bytes.Length,phases=new Dictionary<string,long>()}));
            }
            if(results[0].Status!=results[1].Status||results[0].Value!=results[1].Value)throw new Exception("differential");
        }
    }
    internal static void Audit(){
        int cases=0,optimal=0,infeasible=0;long masks=0;
        foreach(string family in new[]{"nested","deep","forest","infeasible"})
        for(int h=0;h<24;h++){
            var m=Model(family,3420101+h,h%2,true);
            long? best=null;for(int mask=0;mask<1<<m.N;mask++){
                masks++;var x=Enumerable.Range(0,m.N).Select(i=>(long)((mask>>i)&1)).ToArray();
                if(m.Rows.Any(r=>{long v=r.Index.Sum(i=>x[i]);return v<r.L||v>r.U;}))continue;
                long z=MatrixAdmission.Value(m,x);if(best==null||(m.Sense=="min"?z<best:z>best))best=z;
            }
            var e=LaminarDirect.Solve(m)??throw new Exception("admission");LaminarVerifier.Replay(e);
            if(e.Value!=best||e.Status!=(best.HasValue?"Optimal":"Infeasible"))throw new Exception("enumeration");
            if(best.HasValue)optimal++;else infeasible++;
            cases++;Console.WriteLine(JsonSerializer.Serialize(new{kind="case",family,h,e,best},CertifiedQuotient.Json));
        }
        Console.WriteLine(JsonSerializer.Serialize(new{kind="summary",cases,masks,optimal,infeasible,valid=true}));
    }
}
