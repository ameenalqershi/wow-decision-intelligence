using System.Numerics;
using System.Text.Json;
using WowDi.Research.Decomposition;

internal record ClstReceipt(string Source,string Status,string Objective,string Bound,long Den,long[] Lambda,bool[][] Plan,bool ReusedCandidate);
internal static class IndustrialClst
{
    private static void Admit(LotSizingData m)
    {
        if(m.P<1||m.P>60000||m.T<1||m.T>100||m.R<1||m.R>16)throw new ArgumentException("CLST dimensions");
        foreach(var a in new[]{m.D,m.Unit,m.Hold,m.Setup})
            if(a.GetLength(0)!=m.P||a.GetLength(1)!=m.T||a.Cast<long>().Any(x=>x<0||x>1000000))throw new ArgumentException("CLST period data");
        foreach(var a in new[]{m.A,m.B})
            if(a.GetLength(0)!=m.P||a.GetLength(1)!=m.R||a.Cast<long>().Any(x=>x<0||x>1000000))throw new ArgumentException("CLST resource coefficients");
        if(m.Cap.GetLength(0)!=m.R||m.Cap.GetLength(1)!=m.T||m.Cap.Cast<long>().Any(x=>x<0))throw new ArgumentException("CLST capacity");
        for(int p=0;p<m.P;p++){BigInteger q=0;for(int t=0;t<m.T;t++)q+=m.D[p,t];if(q>=LotSizingData.M)throw new ArgumentException("CLST demand profile");}
    }
    private static BigInteger VerifyPlan(LotSizingData m,bool[][] plan)
    {
        if(plan.Length!=m.P)throw new InvalidOperationException("plan products");
        var usage=new BigInteger[m.R,m.T];BigInteger obj=0;
        for(int p=0;p<m.P;p++)
        {
            if(plan[p].Length!=m.T)throw new InvalidOperationException("plan periods");
            BigInteger stock=0;
            for(int t=0;t<m.T;t++)
            {
                BigInteger prod=0;
                if(plan[p][t])for(int j=t;j<m.T&&(j==t||!plan[p][j]);j++)prod+=m.D[p,j];
                int setup=prod>0?1:0;
                stock+=prod-m.D[p,t];
                if(stock<0||prod>LotSizingData.M)throw new InvalidOperationException("stock or production");
                obj+=prod*m.Unit[p,t]+stock*m.Hold[p,t]+setup*m.Setup[p,t];
                for(int r=0;r<m.R;r++)usage[r,t]+=prod*m.A[p,r]+setup*m.B[p,r];
            }
        }
        for(int r=0;r<m.R;r++)for(int t=0;t<m.T;t++)if(usage[r,t]>m.Cap[r,t])throw new InvalidOperationException("capacity");
        return obj;
    }
    private static ClstReceipt Certify(LotSizingData m,int seed,long den,long[] lambda,bool[][] plan,bool reused)
    {
        Admit(m);
        if(den<=0||lambda.Length!=m.R*m.T||lambda.Any(v=>v<0))throw new InvalidOperationException("multiplier profile");
        var matrix=new long[m.R,m.T];for(int r=0;r<m.R;r++)for(int t=0;t<m.T;t++)matrix[r,t]=lambda[r*m.T+t];
        var numerator=IndependentBound.Recompute(m,matrix,den);
        var lb=BigInteger.DivRem(numerator,den,out var rem);if(rem>0)lb++;
        var value=VerifyPlan(m,plan);if(lb>value)throw new InvalidOperationException("bound contradiction");
        return new(SourceIdentity.Hash(m,seed),lb==value?"ProvenOptimal":"CertifiedGap",value.ToString(),lb.ToString(),den,lambda.ToArray(),plan.Select(x=>x.ToArray()).ToArray(),reused);
    }
    internal static ClstReceipt Decide(LotSizingData m,int seed)
    {
        Admit(m);
        var result=LagrangianLotSizing.Run(m,200,1);
        var plan=Enumerable.Range(0,m.P).Select(p=>Enumerable.Range(0,m.T).Select(t=>result.BestPlan[p,t]).ToArray()).ToArray();
        return Certify(m,seed,result.Denominator,result.Multipliers.Cast<long>().ToArray(),plan,false);
    }
    // Re-use is a proposal only. All data and original capacity constraints are checked again.
    internal static ClstReceipt RecheckRevision(LotSizingData m,int seed,ClstReceipt old)
        =>Certify(m,seed,old.Den,old.Lambda,old.Plan,true);
    internal static void Replay(LotSizingData m,int seed,ClstReceipt receipt)
    {
        if(receipt.Source!=SourceIdentity.Hash(m,seed))throw new InvalidOperationException("source revision");
        var c=Certify(m,seed,receipt.Den,receipt.Lambda,receipt.Plan,receipt.ReusedCandidate);
        if(c.Status!=receipt.Status||c.Objective!=receipt.Objective||c.Bound!=receipt.Bound)throw new InvalidOperationException("receipt mismatch");
    }
    internal static void Run(string[] args)
    {
        if(args is ["clst",var products,var output])
        {
            int p=int.Parse(products);int seed=42;
            var m=LotSizingData.Generate(p,20,2,seed);
            var timer=System.Diagnostics.Stopwatch.StartNew();
            var r=Decide(m,seed);double cold=timer.Elapsed.TotalSeconds;
            Replay(m,seed,r);
            m.Cap[0,0]+=10;timer.Restart();
            var revision=RecheckRevision(m,seed,r);double warm=timer.Elapsed.TotalSeconds;
            Replay(m,seed,revision);
            bool staleRejected=false;try{Replay(m,seed,r);}catch(InvalidOperationException){staleRejected=true;}
            if(!staleRejected)throw new Exception("stale CLST accepted");
            bool negativeRejected=false;var bad=r.Lambda.ToArray();bad[0]=-1;
            try{Replay(LotSizingData.Generate(p,20,2,seed),seed,r with{Lambda=bad});}catch(InvalidOperationException){negativeRejected=true;}
            if(!negativeRejected)throw new Exception("negative multiplier accepted");
            using var f=new FileStream(output,FileMode.CreateNew);JsonSerializer.Serialize(f,new{p,seed,initial=r,revision});
            Console.WriteLine(JsonSerializer.Serialize(new{p,variables=3*p*20,nonzeros=9*p*20-p,initial=r.Status,r.Objective,r.Bound,revision=revision.Status,revisionObjective=revision.Objective,revisionBound=revision.Bound,coldSeconds=cold,warmRecheckSeconds=warm,staleRejected,negativeRejected}));
            return;
        }
        if(args is ["clst-import",var path1,var expected])
        {
            // Replay the phase-1 persisted proof using the integrated route; no search is invoked.
            using var doc=JsonDocument.Parse(File.ReadAllBytes(path1));var e=doc.RootElement;
            int p=e.GetProperty("p").GetInt32(),seed=e.GetProperty("seed").GetInt32(),t=e.GetProperty("t").GetInt32(),r=e.GetProperty("r").GetInt32();
            if(p<1||p>60000||t!=20||r!=2||seed!=42)throw new ArgumentException("import profile");
            var m=LotSizingData.Generate(p,t,r,seed);
            if(SourceIdentity.Hash(m,seed)!=expected)throw new InvalidOperationException("trusted source hash");
            long den=e.GetProperty("den").GetInt64();var lambda=e.GetProperty("multipliers").EnumerateArray().Select(x=>x.GetInt64()).ToArray();
            var timer=System.Diagnostics.Stopwatch.StartNew();
            var plan=new bool[p][];
            using(var raw=File.OpenRead(path1+".plan.gz"))using(var gz=new System.IO.Compression.GZipStream(raw,System.IO.Compression.CompressionMode.Decompress))
            {
                byte[] data=new byte[t];for(int i=0;i<p;i++){gz.ReadExactly(data);if(data.Any(x=>x>1))throw new FormatException("plan flag");plan[i]=data.Select(x=>x==1).ToArray();}
                if(gz.ReadByte()!=-1)throw new FormatException("extra flags");
            }
            var cert=Certify(m,seed,den,lambda,plan,false);
            var matrix=new long[r,t];for(int i=0;i<r;i++)for(int j=0;j<t;j++)matrix[i,j]=lambda[i*t+j];
            if(IndependentBound.Recompute(m,matrix,den).ToString()!=e.GetProperty("numerator").GetString())throw new InvalidOperationException("import bound mismatch");
            Console.WriteLine(JsonSerializer.Serialize(new{p,variables=3*p*t,nonzeros=9*p*t-p,cert.Status,cert.Objective,cert.Bound,seconds=timer.Elapsed.TotalSeconds,searchInvoked=false}));
            return;
        }
        if(args is ["clst-replay",var path])
        {
            using var f=File.OpenRead(path);using var doc=JsonDocument.Parse(f);
            var e=doc.RootElement;int p=e.GetProperty("p").GetInt32(),seed=e.GetProperty("seed").GetInt32();
            var m=LotSizingData.Generate(p,20,2,seed);
            Replay(m,seed,e.GetProperty("initial").Deserialize<ClstReceipt>()!);
            m.Cap[0,0]+=10;
            Replay(m,seed,e.GetProperty("revision").Deserialize<ClstReceipt>()!);
            Console.WriteLine("CLST independent process replay: PASS");return;
        }
        throw new ArgumentException("CLST command");
    }
}
