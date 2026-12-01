using System.IO.Compression;
using System.Text.Json;
using System.Diagnostics;
internal record GapUpperCertificate(string Digest,int Resources,int Tasks,long[] Multipliers,long Upper);
internal static class GapUpperVerifier
{
    internal const long D=1L<<40,Limit=1L<<50;
    // Exact, strict row-major optional-assignment grammar; no ignored side constraints.
    internal static void Admit(IntegralMatrix m,int resources,int tasks)
    {
        MatrixAdmission.Check(m);
        if(resources<1||tasks<1||(long)resources*tasks!=m.N||m.Rows.Length!=resources+tasks||m.Sense!="max"||m.Offset!=0||m.Lower.Any(v=>v!=0)||m.Upper.Any(v=>v!=1)||m.Cost.Any(v=>v<0))throw new ArgumentException("GAP grammar");
        for(int i=0;i<resources;i++){
            var r=m.Rows[i];if(r.L!=0||r.U<0||r.Index.Any(j=>j/tasks!=i)||r.Coeff.Any(a=>a<=0))throw new ArgumentException("resource row");
        }
        for(int t=0;t<tasks;t++){
            var r=m.Rows[resources+t];if(r.L!=0||r.U!=1||r.Index.Length!=resources||r.Coeff.Any(a=>a!=1)||r.Index.Any(i=>i%tasks!=t))throw new ArgumentException("task row");
        }
    }
    internal static long Verify(IntegralMatrix m,GapUpperCertificate p)
    {
        Admit(m,p.Resources,p.Tasks);
        if(p.Digest!=MatrixAdmission.Digest(m)||p.Multipliers.Length!=p.Resources||p.Multipliers.Any(a=>a<0||a>Limit))throw new Exception("certificate binding");
        var best=new Int128[p.Tasks];Int128 upper=0;
        // Independently traverse source rows and all variable positions; omitted coefficient is zero.
        for(int i=0;i<p.Resources;i++){
            var r=m.Rows[i];long l=p.Multipliers[i];upper+=(Int128)l*r.U;
            var load=new Dictionary<int,long>();for(int k=0;k<r.Index.Length;k++)load.Add(r.Index[k],r.Coeff[k]);
            for(int t=0;t<p.Tasks;t++){
                int j=i*p.Tasks+t;Int128 a=(Int128)D*m.Cost[j]-(Int128)l*load.GetValueOrDefault(j);
                if(a>best[t])best[t]=a;
            }
        }
        foreach(var a in best)upper+=a;
        long bound=checked((long)(upper/D));if(bound!=p.Upper)throw new Exception("bound");return bound;
    }
}
internal static class GapBound
{
    internal static GapUpperCertificate Produce(IntegralMatrix m,int r,int t)
    {
        GapUpperVerifier.Admit(m,r,t);
        const long D=GapUpperVerifier.D,limit=GapUpperVerifier.Limit;
        var loads=new long[m.N];var median=new long[r];
        for(int i=0;i<r;i++){
            var row=m.Rows[i];var ratios=new List<long>();
            for(int k=0;k<row.Index.Length;k++){
                int j=row.Index[k];long a=row.Coeff[k];loads[j]=a;
                ratios.Add((long)Int128.Min(limit,(Int128)D*m.Cost[j]/a));
            }
            ratios.Sort();median[i]=ratios.Count==0?0:ratios[ratios.Count/2];
        }
        long best=long.MaxValue;long[]? prices=null;
        foreach(int factor in new[]{0,1,2,4,8,16,32}){
            var l=median.Select(v=>(long)Int128.Min(limit,(Int128)v*factor/8)).ToArray();
            Int128 upper=0;
            for(int i=0;i<r;i++)upper+=(Int128)l[i]*m.Rows[i].U;
            for(int j=0;j<t;j++){
                Int128 max=0;for(int i=0;i<r;i++){int k=i*t+j;max=Int128.Max(max,(Int128)D*m.Cost[k]-(Int128)l[i]*loads[k]);}
                upper+=max;
            }
            // Ignore very loose candidates beyond representable bound, not a mathematical assertion.
            if(upper/D>long.MaxValue)continue;
            long b=checked((long)(upper/D));if(b<best){best=b;prices=l;}
        }
        return new(MatrixAdmission.Digest(m),r,t,prices??throw new Exception("zero-price candidate"),best);
    }
    internal static void External(string zipPath,string prior)
    {
        var records=File.ReadLines(prior).Select(l=>JsonDocument.Parse(l)).ToArray();
        using var zip=ZipFile.OpenRead(zipPath);
        foreach(var g in records.GroupBy(d=>d.RootElement.GetProperty("name").GetString()!)){
            string name=g.Key;var a=g.First().RootElement;
            if(!a.GetProperty("admitted").GetBoolean()){Console.WriteLine(JsonSerializer.Serialize(new{name,admitted=false,reason="prior strict file abstention"}));continue;}
            var m=GapExploratoryStudy.ReadMatrix(zip,name);
            var dim=name.Split('_');int r=int.Parse(dim[0][1..]),t=int.Parse(dim[1][1..]);
            string d=MatrixAdmission.Digest(m);if(g.Any(x=>x.RootElement.GetProperty("digest").GetString()!=d))throw new Exception("source changed");
            long start=Stopwatch.GetTimestamp();var p=Produce(m,r,t);long upper=GapUpperVerifier.Verify(m,p);
            long baseline=Enumerable.Range(0,t).Sum(j=>Enumerable.Range(0,r).Max(i=>m.Cost[i*t+j]));
            var values=g.Select(x=>x.RootElement).Where(x=>x.TryGetProperty("Value",out var v)&&v.ValueKind==JsonValueKind.Number).Select(x=>x.GetProperty("Value").GetInt64()).ToArray();
            if(upper>baseline||values.Any(v=>v>upper))throw new Exception("invalid upper");
            Console.WriteLine(JsonSerializer.Serialize(new{name,admitted=true,digest=d,baseline,upper,improvement=baseline-upper,bestPrior=values.Length==0?(long?)null:values.Max(),ticks=Stopwatch.GetTimestamp()-start,frequency=Stopwatch.Frequency,certificate=p},CertifiedQuotient.Json));
        }
    }
    internal static void Audit()
    {
        int cases=0,reject=0,improved=0;long masks=0;
        for(int h=0;h<96;h++){
            var rng=new Random(3360101+h);int r=2,t=4,n=r*t;
            var rows=new List<WeightedRow>();
            for(int i=0;i<r;i++)rows.Add(new(Enumerable.Range(i*t,t).ToArray(),Enumerable.Range(0,t).Select(_=>(long)rng.Next(1,10)).ToArray(),0,rng.Next(2,16)));
            for(int j=0;j<t;j++)rows.Add(new([j,t+j],[1,1],0,1));
            var m=new IntegralMatrix(n,new long[n],Enumerable.Repeat(1L,n).ToArray(),Enumerable.Range(0,n).Select(_=>(long)rng.Next(1,30)).ToArray(),0,"max",rows.ToArray());
            var p=Produce(m,r,t);long upper=GapUpperVerifier.Verify(m,p);
            long best=0;for(int mask=0;mask<1<<n;mask++){
                masks++;var x=Enumerable.Range(0,n).Select(i=>(long)((mask>>i)&1)).ToArray();
                if(rows.Any(row=>row.Index.Select((i,k)=>row.Coeff[k]*x[i]).Sum()>row.U))continue;
                best=Math.Max(best,MatrixAdmission.Value(m,x));
            }
            long trivial=Enumerable.Range(0,t).Sum(j=>Math.Max(m.Cost[j],m.Cost[t+j]));
            if(upper<best||upper>trivial)throw new Exception("enumeration");
            cases++;if(upper<trivial)improved++;
            void Reject(GapUpperCertificate bad){bool ok=false;try{GapUpperVerifier.Verify(m,bad);}catch{ok=true;}if(!ok)throw new Exception("tamper");reject++;}
            Reject(p with{Upper=p.Upper-1});Reject(p with{Digest="wrong"});
            var l=p.Multipliers.ToArray();l[0]=-1;Reject(p with{Multipliers=l});
            Reject(p with{Tasks=t+1});
            Console.WriteLine(JsonSerializer.Serialize(new{kind="case",h,m,p,best,trivial},CertifiedQuotient.Json));
        }
        Console.WriteLine(JsonSerializer.Serialize(new{kind="summary",cases,masks,reject,improved,valid=true}));
    }
}
