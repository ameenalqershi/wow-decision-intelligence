using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.Json;
internal static class GapLpBound
{
    private const long D=GapUpperVerifier.D,Limit=GapUpperVerifier.Limit;
    private static class Native {
        const string Lib="highs.so";
        [DllImport(Lib)]internal static extern IntPtr Highs_create();
        [DllImport(Lib)]internal static extern void Highs_destroy(IntPtr h);
        [DllImport(Lib)]internal static extern int Highs_setBoolOptionValue(IntPtr h,string name,int value);
        [DllImport(Lib)]internal static extern int Highs_setIntOptionValue(IntPtr h,string name,int value);
        [DllImport(Lib)]internal static extern int Highs_setDoubleOptionValue(IntPtr h,string name,double value);
        [DllImport(Lib)]internal static extern int Highs_passLp(IntPtr h,int n,int m,int nnz,int format,int sense,double offset,double[] cost,double[] cl,double[] cu,double[] rl,double[] ru,int[] start,int[] idx,double[] vals);
        [DllImport(Lib)]internal static extern int Highs_run(IntPtr h);
        [DllImport(Lib)]internal static extern int Highs_getModelStatus(IntPtr h);
        [DllImport(Lib)]internal static extern int Highs_getSolution(IntPtr h,[Out]double[] x,[Out]double[] cd,[Out]double[] rv,[Out]double[] rd);
        [DllImport(Lib)]internal static extern int Highs_getDoubleInfoValue(IntPtr h,string name,out double value);
    }
    internal static (GapUpperCertificate Proof,string LpStatus,double? LpValue) Produce(IntegralMatrix m,int r,int t,GapUpperCertificate prior){
        GapUpperVerifier.Admit(m,r,t);
        var start=new List<int>();var idx=new List<int>();var a=new List<double>();
        foreach(var row in m.Rows){start.Add(idx.Count);idx.AddRange(row.Index);a.AddRange(row.Coeff.Select(v=>(double)v));}
        var h=Native.Highs_create();if(h==IntPtr.Zero)throw new Exception("LP create");
        void Ok(int rc){if(rc<0)throw new Exception("LP native call");}
        try{
            Ok(Native.Highs_setBoolOptionValue(h,"output_flag",0));Ok(Native.Highs_setIntOptionValue(h,"threads",1));
            Ok(Native.Highs_setDoubleOptionValue(h,"time_limit",.5));
            Ok(Native.Highs_passLp(h,m.N,m.Rows.Length,idx.Count,2,-1,0,m.Cost.Select(v=>(double)v).ToArray(),new double[m.N],Enumerable.Repeat(1d,m.N).ToArray(),new double[m.Rows.Length],m.Rows.Select(row=>(double)row.U).ToArray(),start.ToArray(),idx.ToArray(),a.ToArray()));
            Ok(Native.Highs_run(h));int status=Native.Highs_getModelStatus(h);
            if(status!=7)return(prior,"native-"+status,null);
            var dual=new double[m.Rows.Length];
            Ok(Native.Highs_getSolution(h,new double[m.N],new double[m.N],new double[m.Rows.Length],dual));
            Ok(Native.Highs_getDoubleInfoValue(h,"objective_function_value",out double obj));
            if(!double.IsFinite(obj)||dual.Take(r).Any(v=>!double.IsFinite(v)))return(prior,"nonfinite",null);
            var loads=new long[m.N];for(int i=0;i<r;i++)for(int k=0;k<m.Rows[i].Index.Length;k++)loads[m.Rows[i].Index[k]]=m.Rows[i].Coeff[k];
            var best=prior;
            // Floating prices are suggestions only. Every nonnegative dyadic price defines a valid bound.
            foreach(double factor in new[]{.999999,1d,1.000001}){
                var l=dual.Take(r).Select(v=>(long)Math.Clamp(Math.Round(v*D*factor),0d,(double)Limit)).ToArray();
                Int128 sum=0;
                for(int i=0;i<r;i++)sum+=(Int128)l[i]*m.Rows[i].U;
                for(int j=0;j<t;j++){
                    Int128 max=0;for(int i=0;i<r;i++){int k=i*t+j;max=Int128.Max(max,(Int128)D*m.Cost[k]-(Int128)l[i]*loads[k]);}sum+=max;
                }
                if(sum/D>long.MaxValue)continue;
                var p=new GapUpperCertificate(prior.Digest,r,t,l,(long)(sum/D));GapUpperVerifier.Verify(m,p);
                if(p.Upper<best.Upper)best=p;
            }
            return(best,"Optimal",obj);
        }finally{Native.Highs_destroy(h);}
    }
    private static readonly string[] Classes=["r10_t100_c25_d","r10_t500_c50_s","r10_t1000_c75_d","r10_t100_c75_s","r50_t100_c50_d","r50_t500_c75_s","r50_t1000_c25_d","r50_t100_c25_s","r100_t100_c75_d","r100_t500_c25_s","r100_t1000_c50_d","r100_t1000_c75_s"];
    internal static void External(string archive,string output){
        using var zip=ZipFile.OpenRead(archive);using var evidence=new FileStream(output,FileMode.CreateNew);
        foreach(string c in Classes){
            string name=c+"_GEN12";IntegralMatrix m;
            try{m=GapExploratoryStudy.ReadMatrix(zip,name);}catch(Exception e)when(e is FormatException or ArgumentException or OverflowException){Console.WriteLine(JsonSerializer.Serialize(new{name,admitted=false,reason=e.Message}));continue;}
            var dim=c.Split('_');int r=int.Parse(dim[0][1..]),t=int.Parse(dim[1][1..]);
            var s=Stopwatch.GetTimestamp();var old=GapBound.Produce(m,r,t);GapUpperVerifier.Verify(m,old);var middle=Stopwatch.GetTimestamp();
            var (p,status,lp)=Produce(m,r,t,old);GapUpperVerifier.Verify(m,p);
            var end=Stopwatch.GetTimestamp();
            var native=MatrixReference.Highs(m);var wrap=MatrixStudy.Wrap(m,old.Digest,"HiGHS",native);MatrixVerifier.Replay(wrap);
            if(wrap.Value>p.Upper)throw new Exception("primal exceeds proof");
            var dec=GapExploratoryStudy.ReplayDecimal(zip,name,wrap.X,wrap.Value);
            var record=new GapLpEvidence(name,m,old,p,status,lp,wrap.Status,wrap.Value,wrap.X,dec);
            var b=JsonSerializer.SerializeToUtf8Bytes(record,CertifiedQuotient.Json);evidence.Write(b);evidence.WriteByte(10);evidence.Flush(true);
            Console.WriteLine(JsonSerializer.Serialize(new{name,admitted=true,old=old.Upper,upper=p.Upper,lpStatus=status,lpValue=lp,native=wrap.Status,value=wrap.Value,formal=wrap.X!=null&&wrap.Value==p.Upper,oldMs=(middle-s)*1000d/Stopwatch.Frequency,extraMs=(end-middle)*1000d/Stopwatch.Frequency,bytes=b.Length}));
        }
    }
    internal static void Replay(string archive,string evidence){
        using var zip=ZipFile.OpenRead(archive);int count=0,formal=0,rejected=0;
        foreach(string line in File.ReadLines(evidence)){
            var e=JsonSerializer.Deserialize<GapLpEvidence>(line,CertifiedQuotient.Json)!;
            var m=GapExploratoryStudy.ReadMatrix(zip,e.Name);
            if(MatrixAdmission.Digest(m)!=MatrixAdmission.Digest(e.Source))throw new Exception("source");
            long a=GapUpperVerifier.Verify(m,e.Old),b=GapUpperVerifier.Verify(m,e.New);
            if(b>a)throw new Exception("bound");
            if((e.X!=null)!=(e.NativeStatus is "Optimal" or "Feasible")||(e.X!=null)!=e.Value.HasValue)throw new Exception("status");
            if(e.X!=null&&(MatrixAdmission.Value(m,e.X)!=e.Value||e.Value>b))throw new Exception("primal");
            if(GapExploratoryStudy.ReplayDecimal(zip,e.Name,e.X,e.Value)!=e.DecimalValue)throw new Exception("decimal");
            count++;if(e.X!=null&&e.Value==b)formal++;
            foreach(var bad in new[]{e.New with{Upper=b-1},e.New with{Digest="wrong"}}){
                bool ok=false;try{GapUpperVerifier.Verify(m,bad);}catch{ok=true;}if(!ok)throw new Exception("tamper");rejected++;
            }
        }
        Console.WriteLine(JsonSerializer.Serialize(new{count,formal,rejected,valid=true}));
    }
    internal static void Audit(){
        int cases=0,improved=0,closed=0;long masks=0;
        for(int h=0;h<96;h++){
            var rng=new Random(3450101+h);int r=2,t=4,n=r*t;var rows=new List<WeightedRow>();
            for(int i=0;i<r;i++)rows.Add(new(Enumerable.Range(i*t,t).ToArray(),Enumerable.Range(0,t).Select(_=>(long)rng.Next(1,10)).ToArray(),0,rng.Next(2,16)));
            for(int j=0;j<t;j++)rows.Add(new([j,t+j],[1,1],0,1));
            var m=new IntegralMatrix(n,new long[n],Enumerable.Repeat(1L,n).ToArray(),Enumerable.Range(0,n).Select(_=>(long)rng.Next(1,30)).ToArray(),0,"max",rows.ToArray());
            var old=GapBound.Produce(m,r,t);var (p,status,lp)=Produce(m,r,t,old);long upper=GapUpperVerifier.Verify(m,p);
            long best=0;for(int mask=0;mask<1<<n;mask++){
                masks++;var x=Enumerable.Range(0,n).Select(i=>(long)((mask>>i)&1)).ToArray();
                if(rows.Any(row=>row.Index.Select((i,k)=>row.Coeff[k]*x[i]).Sum()>row.U))continue;
                best=Math.Max(best,MatrixAdmission.Value(m,x));
            }
            if(upper<best||upper>old.Upper)throw new Exception("enumeration");
            cases++;if(upper<old.Upper)improved++;if(upper==best)closed++;
            Console.WriteLine(JsonSerializer.Serialize(new{kind="case",h,m,old,p,status,lp,best},CertifiedQuotient.Json));
        }
        Console.WriteLine(JsonSerializer.Serialize(new{kind="summary",cases,masks,improved,closed,valid=true}));
    }
}
internal record GapLpEvidence(string Name,IntegralMatrix Source,GapUpperCertificate Old,GapUpperCertificate New,string LpStatus,double? LpValue,string NativeStatus,long? Value,long[]? X,string? DecimalValue);
