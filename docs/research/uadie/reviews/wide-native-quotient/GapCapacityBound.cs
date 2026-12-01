using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
internal record GapCapacityCertificate(string Digest,int Resources,int Tasks,long[] Multipliers,long Upper,int ImpossibleArcs);
internal record GapCapacityEvidence(string Name,IntegralMatrix Source,GapUpperCertificate Prior,GapCapacityCertificate Bound,long[] X,long Value,string? DecimalValue);
internal static class GapCapacityBound
{
    internal static GapCapacityCertificate Produce(IntegralMatrix m,GapUpperCertificate prior){
        GapUpperVerifier.Verify(m,prior);
        int r=prior.Resources,t=prior.Tasks;const long D=GapUpperVerifier.D;
        var loads=new long[m.N];int impossible=0;
        for(int i=0;i<r;i++){var row=m.Rows[i];for(int k=0;k<row.Index.Length;k++)loads[row.Index[k]]=row.Coeff[k];}
        for(int k=0;k<m.N;k++)if(loads[k]>m.Rows[k/t].U)impossible++;
        GapCapacityCertificate? best=null;
        foreach(var l in new[]{prior.Multipliers,new long[r]}){
            Int128 sum=0;for(int i=0;i<r;i++)sum+=(Int128)l[i]*m.Rows[i].U;
            for(int j=0;j<t;j++){
                Int128 z=0;for(int i=0;i<r;i++){
                    int k=i*t+j;if(loads[k]>m.Rows[i].U)continue;
                    z=Int128.Max(z,(Int128)D*m.Cost[k]-(Int128)l[i]*loads[k]);
                }sum+=z;
            }
            var p=new GapCapacityCertificate(prior.Digest,r,t,l.ToArray(),checked((long)(sum/D)),impossible);
            if(best==null||p.Upper<best.Upper)best=p;
        }
        return best!;
    }
    internal static long Verify(IntegralMatrix m,GapCapacityCertificate p){
        GapUpperVerifier.Admit(m,p.Resources,p.Tasks);
        if(p.Digest!=MatrixAdmission.Digest(m)||p.Multipliers.Length!=p.Resources||p.Multipliers.Any(x=>x<0||x>GapUpperVerifier.Limit))throw new Exception("binding");
        const long D=GapUpperVerifier.D;var maxima=new Int128[p.Tasks];Int128 total=0;int impossible=0;
        for(int i=0;i<p.Resources;i++){
            var row=m.Rows[i];long l=p.Multipliers[i];total+=(Int128)l*row.U;
            var map=new Dictionary<int,long>();for(int k=0;k<row.Index.Length;k++)map.Add(row.Index[k],row.Coeff[k]);
            for(int j=0;j<p.Tasks;j++){
                int k=i*p.Tasks+j;long a=map.GetValueOrDefault(k);
                if(a>row.U){impossible++;continue;}
                maxima[j]=Int128.Max(maxima[j],(Int128)D*m.Cost[k]-(Int128)l*a);
            }
        }
        foreach(var a in maxima)total+=a;
        if(impossible!=p.ImpossibleArcs||total/D!=p.Upper)throw new Exception("exact filtered bound");
        return p.Upper;
    }
    private static readonly string[] Classes=["r10_t100_c25_d","r10_t500_c50_s","r10_t1000_c75_d","r10_t100_c75_s","r50_t100_c50_d","r50_t500_c75_s","r50_t1000_c25_d","r50_t100_c25_s","r100_t100_c75_d","r100_t500_c25_s","r100_t1000_c50_d","r100_t1000_c75_s"];
    internal static void External(string archive,string evidence){
        using var zip=ZipFile.OpenRead(archive);using var stream=new FileStream(evidence,FileMode.CreateNew);
        foreach(string c in Classes){
            string name=c+"_GEN15";IntegralMatrix m;
            try{m=GapExploratoryStudy.ReadMatrix(zip,name);}catch(Exception ex)when(ex is FormatException or ArgumentException or OverflowException){Console.WriteLine(JsonSerializer.Serialize(new{name,admitted=false,reason=ex.Message}));continue;}
            var dim=c.Split('_');int r=int.Parse(dim[0][1..]),t=int.Parse(dim[1][1..]);
            var old=GapBound.Produce(m,r,t);var (prior,_,_)=GapLpBound.Produce(m,r,t,old);GapUpperVerifier.Verify(m,prior);
            var x=GapPrimal.Construct(m,r,t,prior,true);long value=MatrixAdmission.Value(m,x);
            long start=Stopwatch.GetTimestamp();var p=Produce(m,prior);long upper=Verify(m,p);
            double ms=(Stopwatch.GetTimestamp()-start)*1000d/Stopwatch.Frequency;
            if(upper>prior.Upper||upper<value)throw new Exception("bound ordering");
            var dec=GapExploratoryStudy.ReplayDecimal(zip,name,x,value);
            var e=new GapCapacityEvidence(name,m,prior,p,x,value,dec);
            stream.Write(JsonSerializer.SerializeToUtf8Bytes(e,CertifiedQuotient.Json));stream.WriteByte(10);stream.Flush(true);
            Console.WriteLine(JsonSerializer.Serialize(new{name,admitted=true,variables=m.N,prior=prior.Upper,upper,value,impossible=p.ImpossibleArcs,oldClosed=value==prior.Upper,closed=value==upper,ms}));
        }
    }
    internal static void Replay(string archive,string evidence){
        using var zip=ZipFile.OpenRead(archive);int count=0,closed=0,rejected=0;
        foreach(string l in File.ReadLines(evidence)){
            var e=JsonSerializer.Deserialize<GapCapacityEvidence>(l,CertifiedQuotient.Json)!;
            var m=GapExploratoryStudy.ReadMatrix(zip,e.Name);
            if(MatrixAdmission.Digest(m)!=MatrixAdmission.Digest(e.Source))throw new Exception("source");
            long upper=Verify(m,e.Bound),old=GapUpperVerifier.Verify(m,e.Prior);
            if(MatrixAdmission.Value(m,e.X)!=e.Value||e.Value>upper||upper>old||GapExploratoryStudy.ReplayDecimal(zip,e.Name,e.X,e.Value)!=e.DecimalValue)throw new Exception("result");
            foreach(var p in new[]{e.Bound with{Upper=upper-1},e.Bound with{ImpossibleArcs=e.Bound.ImpossibleArcs+1},e.Bound with{Digest="wrong"}}){
                bool ok=false;try{Verify(m,p);}catch{ok=true;}if(!ok)throw new Exception("tamper");rejected++;
            }
            count++;if(e.Value==upper)closed++;
        }
        Console.WriteLine(JsonSerializer.Serialize(new{count,closed,rejected,valid=true}));
    }
    internal static void Audit(){
        int cases=0,tighter=0,oldClosed=0,closed=0,rejected=0,impossible=0;long masks=0;
        for(int h=0;h<128;h++){
            var rng=new Random(3630101+h);int r=2,t=4,n=r*t;var rows=new List<WeightedRow>();
            for(int i=0;i<r;i++){
                long[] a=Enumerable.Range(0,t).Select(_=>(long)rng.Next(0,10)).ToArray();var k=Enumerable.Range(0,t).Where(j=>a[j]>0).ToArray();
                rows.Add(new(k.Select(j=>i*t+j).ToArray(),k.Select(j=>a[j]).ToArray(),0,rng.Next(0,12)));
            }
            for(int j=0;j<t;j++)rows.Add(new([j,t+j],[1,1],0,1));
            var m=new IntegralMatrix(n,new long[n],Enumerable.Repeat(1L,n).ToArray(),Enumerable.Range(0,n).Select(_=>(long)rng.Next(0,30)).ToArray(),0,"max",rows.ToArray());
            var b=GapBound.Produce(m,r,t);var p=Produce(m,b);long u=Verify(m,p),best=0;
            for(int mask=0;mask<1<<n;mask++){
                masks++;var x=Enumerable.Range(0,n).Select(i=>(long)((mask>>i)&1)).ToArray();
                if(rows.Any(row=>row.Index.Select((i,k)=>row.Coeff[k]*x[i]).Sum()>row.U))continue;
                best=Math.Max(best,MatrixAdmission.Value(m,x));
            }
            if(u<best||u>b.Upper)throw new Exception("counterexample");
            if(u<b.Upper)tighter++;if(u==best)closed++;if(b.Upper==best)oldClosed++;impossible+=p.ImpossibleArcs;cases++;
            bool bad=false;try{Verify(m,p with{Upper=u-1});}catch{bad=true;}if(!bad)throw new Exception("tamper");rejected++;
            Console.WriteLine(JsonSerializer.Serialize(new{kind="case",h,m,b,p,best},CertifiedQuotient.Json));
        }
        Console.WriteLine(JsonSerializer.Serialize(new{kind="summary",cases,masks,tighter,oldClosed,closed,impossible,rejected,valid=true}));
    }
}
