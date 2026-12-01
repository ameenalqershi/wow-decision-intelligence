using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
internal record GapPrimalEvidence(string Name,IntegralMatrix Source,GapUpperCertificate Bound,string Arm,string Status,long? Value,long[]? X,string? DecimalValue,string Assurance);
internal static class GapPrimal
{
    internal static long[] Construct(IntegralMatrix m,int r,int t,GapUpperCertificate bound,bool repair){
        GapUpperVerifier.Admit(m,r,t);GapUpperVerifier.Verify(m,bound);
        var loads=new long[m.N];var capacity=m.Rows.Take(r).Select(row=>row.U).ToArray();
        for(int i=0;i<r;i++)for(int k=0;k<m.Rows[i].Index.Length;k++)loads[m.Rows[i].Index[k]]=m.Rows[i].Coeff[k];
        double Relative(int i,int j)=>capacity[i]==0?(loads[i*t+j]==0?0:double.PositiveInfinity):(double)loads[i*t+j]/capacity[i];
        var profit=new long[t];var cheapest=new double[t];var scarcity=new int[t];
        for(int j=0;j<t;j++){
            profit[j]=Enumerable.Range(0,r).Max(i=>m.Cost[i*t+j]);
            cheapest[j]=Enumerable.Range(0,r).Min(i=>Relative(i,j));
            scarcity[j]=Enumerable.Range(0,r).Count(i=>loads[i*t+j]<=capacity[i]);
        }
        long best=-1;long[]? result=null;
        for(int policy=0;policy<4;policy++){
            var remaining=capacity.ToArray();var owner=Enumerable.Repeat(-1,t).ToArray();
            int[] order=(policy switch{
                0=>Enumerable.Range(0,t).OrderByDescending(j=>profit[j]),
                1=>Enumerable.Range(0,t).OrderByDescending(j=>profit[j]/Math.Max(1e-12,cheapest[j])),
                2=>Enumerable.Range(0,t).OrderBy(j=>scarcity[j]).ThenByDescending(j=>profit[j]),
                _=>Enumerable.Range(0,t).OrderByDescending(j=>profit[j]).ThenBy(j=>cheapest[j])
            }).ThenBy(j=>j).ToArray();
            int Find(int j,int excluded=-1,long minProfit=1){
                int pick=-1;double bestScore=double.NegativeInfinity;
                for(int i=0;i<r;i++){
                    int k=i*t+j;if(i==excluded||loads[k]>remaining[i]||m.Cost[k]<minProfit)continue;
                    double score=policy==3?(double)m.Cost[k]-(double)bound.Multipliers[i]/GapUpperVerifier.D*loads[k]:
                        policy==0?m.Cost[k]:m.Cost[k]/Math.Max(1e-12,Relative(i,j));
                    if(pick<0||score>bestScore||score==bestScore&&Relative(i,j)<Relative(pick,j)){pick=i;bestScore=score;}
                }return pick;
            }
            foreach(int j in order){int i=Find(j);if(i>=0){owner[j]=i;remaining[i]-=loads[i*t+j];}}
            if(repair){
                // One relocation of an existing task, followed by insertion of an unassigned task.
                // Bound search work; all capacity and nondecrease checks are exact.
                long probes=0;
                foreach(int j in order){
                    if(owner[j]>=0)continue;
                    int direct=Find(j);if(direct>=0){owner[j]=direct;remaining[direct]-=loads[direct*t+j];continue;}
                    bool inserted=false;
                    for(int k=0;k<t&&!inserted&&probes<200000;k++){
                        int i=owner[k];if(i<0||m.Cost[i*t+j]<=0||loads[i*t+j]>remaining[i]+loads[i*t+k])continue;
                        for(int a=0;a<r&&probes<200000;a++){
                            probes++;if(a==i||loads[a*t+k]>remaining[a]||m.Cost[a*t+k]<m.Cost[i*t+k])continue;
                            remaining[a]-=loads[a*t+k];remaining[i]+=loads[i*t+k]-loads[i*t+j];owner[k]=a;owner[j]=i;inserted=true;break;
                        }
                    }
                    if(probes>=200000)break;
                }
            }
            var x=new long[m.N];for(int j=0;j<t;j++)if(owner[j]>=0)x[owner[j]*t+j]=1;
            long value=MatrixAdmission.Value(m,x);if(value>best){best=value;result=x;}
        }
        return result??throw new Exception("empty candidate");
    }
    private static readonly string[] Classes=["r10_t100_c25_d","r10_t500_c50_s","r10_t1000_c75_d","r10_t100_c75_s","r50_t100_c50_d","r50_t500_c75_s","r50_t1000_c25_d","r50_t100_c25_s","r100_t100_c75_d","r100_t500_c25_s","r100_t1000_c50_d","r100_t1000_c75_s"];
    internal static void Run(string archive,string output){
        using var zip=ZipFile.OpenRead(archive);using var stream=new FileStream(output,FileMode.CreateNew);
        int pos=0;foreach(string c in Classes){
            string name=c+"_GEN13";IntegralMatrix m;
            try{m=GapExploratoryStudy.ReadMatrix(zip,name);}catch(Exception ex)when(ex is FormatException or ArgumentException or OverflowException){Console.WriteLine(JsonSerializer.Serialize(new{name,admitted=false,reason=ex.Message}));pos++;continue;}
            var dim=c.Split('_');int r=int.Parse(dim[0][1..]),t=int.Parse(dim[1][..].TrimStart('t'));
            var old=GapBound.Produce(m,r,t);var (bound,lpStatus,lpValue)=GapLpBound.Produce(m,r,t,old);GapUpperVerifier.Verify(m,bound);
            string[] arms=["greedy","repair","CP-SAT","HiGHS"];var values=new Dictionary<string,long?>();
            for(int j=0;j<4;j++){
                string arm=arms[(pos+j)%4];long start=Stopwatch.GetTimestamp();long[]? x;long? value;string status;
                if(arm is "greedy" or "repair"){x=Construct(m,r,t,bound,arm=="repair");value=MatrixAdmission.Value(m,x);status="Feasible";}
                else{var e=MatrixStudy.Wrap(m,bound.Digest,arm,arm=="CP-SAT"?MatrixDispatcher.Original(m):MatrixReference.Highs(m));MatrixVerifier.Replay(e);x=e.X;value=e.Value;status=e.Status;}
                if(value>bound.Upper)throw new Exception("primal exceeds upper");
                string assurance=x!=null&&value==bound.Upper?"ProvenOptimal":MatrixVerifier.Assurance(status,false);
                var dec=GapExploratoryStudy.ReplayDecimal(zip,name,x,value);
                var e0=new GapPrimalEvidence(name,m,bound,arm,status,value,x,dec,assurance);
                long ticks=Stopwatch.GetTimestamp()-start;var b=JsonSerializer.SerializeToUtf8Bytes(e0,CertifiedQuotient.Json);stream.Write(b);stream.WriteByte(10);stream.Flush(true);
                values[arm]=value;Console.WriteLine(JsonSerializer.Serialize(new{name,admitted=true,arm,status,value,upper=bound.Upper,assurance,lpStatus,lpValue,ms=ticks*1000d/Stopwatch.Frequency,bytes=b.Length}));
            }
            if(values["repair"]<values["greedy"])throw new Exception("repair regression");
            pos++;
        }
    }
    internal static void Replay(string archive,string evidence){
        using var zip=ZipFile.OpenRead(archive);int count=0,formal=0,reject=0;
        foreach(string line in File.ReadLines(evidence)){
            var e=JsonSerializer.Deserialize<GapPrimalEvidence>(line,CertifiedQuotient.Json)!;var m=GapExploratoryStudy.ReadMatrix(zip,e.Name);
            if(MatrixAdmission.Digest(m)!=MatrixAdmission.Digest(e.Source))throw new Exception("identity");
            long upper=GapUpperVerifier.Verify(m,e.Bound);bool has=e.Status is "Optimal" or "Feasible";
            if(has!=(e.X!=null)||has!=e.Value.HasValue||has&&(MatrixAdmission.Value(m,e.X!)!=e.Value||e.Value>upper))throw new Exception("witness");
            if(GapExploratoryStudy.ReplayDecimal(zip,e.Name,e.X,e.Value)!=e.DecimalValue)throw new Exception("decimal");
            if(e.Assurance!=(has&&e.Value==upper?"ProvenOptimal":MatrixVerifier.Assurance(e.Status,false)))throw new Exception("assurance");
            count++;if(e.Assurance=="ProvenOptimal")formal++;
            if(e.X!=null){var x=e.X.ToArray();x[0]=2;bool ok=false;try{MatrixAdmission.Value(m,x);}catch{ok=true;}if(!ok)throw new Exception("domain");reject++;}
        }
        Console.WriteLine(JsonSerializer.Serialize(new{count,formal,reject,valid=true}));
    }
}
