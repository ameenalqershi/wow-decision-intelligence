using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using Google.OrTools.Sat;
internal record GapBudgetEvidence(string Name,string Arm,IntegralMatrix Source,GapUpperCertificate? Bound,GapFixCertificate? Fix,string Status,long? Value,long[]? X,string? DecimalValue,string Assurance,[property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] GapCapacityCertificate? Capacity=null,[property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] GapCombinedProof? Combined=null);
internal static class GapBudgetStudy
{
    private static readonly string[] Classes=["r10_t100_c25_d","r10_t500_c50_s","r10_t1000_c75_d","r10_t100_c75_s","r50_t100_c50_d","r50_t500_c75_s","r50_t1000_c25_d","r50_t100_c25_s","r100_t100_c75_d","r100_t500_c25_s","r100_t1000_c50_d","r100_t1000_c75_s"];
    private const int Budget=2500,WorkerBudget=2100,Reserve=350;
    private static NetworkDecision Cp(IntegralMatrix m,Func<double> remaining,long[]? hint){
        var cp=new CpModel();var x=Enumerable.Range(0,m.N).Select(i=>cp.NewIntVar(m.Lower[i],m.Upper[i],"x"+i)).ToArray();
        foreach(var row in m.Rows)cp.AddLinearConstraint(LinearExpr.WeightedSum(row.Index.Select(i=>x[i]),row.Coeff),row.L,row.U);
        cp.Minimize(LinearExpr.WeightedSum(x,MatrixAdmission.MinCost(m)));
        if(hint!=null)for(int i=0;i<m.N;i++)cp.AddHint(x[i],hint[i]);
        double seconds=remaining();if(seconds<=0)return new("Unknown",null,null,null,null);
        using var solver=new CpSolver{StringParameters="num_search_workers:1 random_seed:1320101 max_time_in_seconds:"+seconds.ToString("F6",CultureInfo.InvariantCulture)};
        var status=solver.Solve(cp);
        if(status is not(CpSolverStatus.Optimal or CpSolverStatus.Feasible))return new(status.ToString(),null,null,null,null);
        var bits=x.Select(v=>solver.Value(v)).ToArray();long value=MatrixAdmission.Value(m,bits);
        return new(status.ToString(),-value,bits,null,null);
    }
    internal static void Verify(ZipArchive zip,GapBudgetEvidence e){
        var m=GapExploratoryStudy.ReadMatrix(zip,e.Name);
        if(MatrixAdmission.Digest(m)!=MatrixAdmission.Digest(e.Source))throw new Exception("source identity");
        bool has=e.Status is "Optimal" or "Feasible";
        if(has!=(e.X!=null)||has!=e.Value.HasValue)throw new Exception("status");
        if(has&&MatrixAdmission.Value(m,e.X!)!=e.Value)throw new Exception("source witness");
        if(GapExploratoryStudy.ReplayDecimal(zip,e.Name,e.X,e.Value)!=e.DecimalValue)throw new Exception("decimal witness");
        long? upper=e.Bound==null?null:GapUpperVerifier.Verify(m,e.Bound);
        if(e.Capacity!=null){long cap=GapCapacityBound.Verify(m,e.Capacity);if(upper==null||cap>upper)throw new Exception("capacity bound ordering");upper=cap;}
        if(e.Value>upper)throw new Exception("bound");
        if(e.Combined!=null){GapCombined.Verify(m,e.Combined);if(e.Capacity==null||e.Combined.Bound.Digest!=e.Capacity.Digest||e.Combined.Bound.Upper!=e.Capacity.Upper||!e.Combined.Bound.Multipliers.SequenceEqual(e.Capacity.Multipliers)||e.X==null||e.Value<e.Combined.Lower||e.Combined.Excluded.Any(k=>e.X[k]!=0))throw new Exception("combined binding");}
        if(e.Fix!=null){GapReducedCost.Verify(m,e.Fix);if(e.Bound==null||e.Fix.Bound.Digest!=e.Bound.Digest||e.Fix.Bound.Upper!=e.Bound.Upper||!e.Fix.Bound.Multipliers.SequenceEqual(e.Bound.Multipliers)||e.Value<e.Fix.Lower)throw new Exception("fix binding");}
        string expected=has&&upper.HasValue&&e.Value==upper?"ProvenOptimal":MatrixVerifier.Assurance(e.Status,false);
        if(expected!=e.Assurance)throw new Exception("assurance");
    }
    internal static void Worker(string archive,string name,string arm,string file){
        var clock=Stopwatch.StartNew();using var zip=ZipFile.OpenRead(archive);IntegralMatrix m;
        try{m=GapExploratoryStudy.ReadMatrix(zip,name);}catch(Exception ex)when(ex is FormatException or ArgumentException or OverflowException){Console.WriteLine(JsonSerializer.Serialize(new{name,arm,admitted=false,status="Rejected",reason=ex.Message,workerMs=clock.Elapsed.TotalMilliseconds}));return;}
        double Remaining()=>Math.Max(0,(WorkerBudget-Reserve-clock.Elapsed.TotalMilliseconds)/1000);
        var dim=name.Split('_');int r=int.Parse(dim[0][1..]),t=int.Parse(dim[1][1..]);
        bool filtered=arm is "capacity" or "combined";GapCapacityCertificate? cap=null;GapCombinedProof? combined=null;
        GapUpperCertificate? b=null;GapFixCertificate? f=null;long[]? x=null;long? value=null;string status;
        if(arm=="CP-SAT"||arm=="HiGHS"){
            var native=arm=="CP-SAT"?Cp(m,Remaining,null):MatrixReference.Highs(m,Remaining);
            var e=MatrixStudy.Wrap(m,MatrixAdmission.Digest(m),arm,native);MatrixVerifier.Replay(e);
            x=e.X;value=e.Value;status=e.Status;
        }else{
            b=GapBound.Produce(m,r,t);GapUpperVerifier.Verify(m,b);
            x=GapPrimal.Construct(m,r,t,b,false);value=MatrixAdmission.Value(m,x);status="Feasible";
            if(filtered){cap=GapCapacityBound.Produce(m,b);GapCapacityBound.Verify(m,cap);}
            if(value<(cap?.Upper??b.Upper)&&Remaining()>.75){
                var (lp,_,_)=GapLpBound.Produce(m,r,t,b);b=lp;
                var repaired=GapPrimal.Construct(m,r,t,b,true);long v=MatrixAdmission.Value(m,repaired);if(v>value){x=repaired;value=v;}
                if(filtered){cap=GapCapacityBound.Produce(m,b);GapCapacityBound.Verify(m,cap);}
            }
            if(value<(cap?.Upper??b.Upper)&&Remaining()>.30){
                int[] exclusions;
                if(filtered){
                    combined=GapCombined.Produce(m,cap!,x);
                    if(arm=="capacity"){var impossible=m.Rows.Take(r).SelectMany(row=>row.Index.Where((k,j)=>row.Coeff[j]>row.U)).Order().ToArray();combined=combined with{Excluded=impossible};}
                    GapCombined.Verify(m,combined);exclusions=combined.Excluded;
                }else{f=GapReducedCost.Produce(m,b,x);GapReducedCost.Verify(m,f);exclusions=f.Excluded;}
                var upper=m.Upper.ToArray();foreach(int k in exclusions)upper[k]=0;
                var reduced=m with{Upper=upper};
                var native=Cp(reduced,Remaining,x);
                if(native.Flow!=null){long v=MatrixAdmission.Value(m,native.Flow);if(v>=value){x=native.Flow;value=v;status=native.Status;}}
            }
        }
        var dec=GapExploratoryStudy.ReplayDecimal(zip,name,x,value);
        string assurance=x!=null&&b!=null&&value==(cap?.Upper??b.Upper)?"ProvenOptimal":MatrixVerifier.Assurance(status,false);
        var record=new GapBudgetEvidence(name,arm,m,b,f,status,value,x,dec,assurance,cap,combined);Verify(zip,record);
        var bytes=JsonSerializer.SerializeToUtf8Bytes(record,CertifiedQuotient.Json);
        using(var fs=new FileStream(file,FileMode.CreateNew)){fs.Write(bytes);fs.Flush(true);}
        Console.WriteLine(JsonSerializer.Serialize(new{name,arm,admitted=true,status,value,upper=cap?.Upper??b?.Upper,assurance,excluded=combined?.Excluded.Length??f?.Excluded.Length??0,capacityImpossible=cap?.ImpossibleArcs??0,workerMs=clock.Elapsed.TotalMilliseconds,bytes=bytes.Length}));
    }
    internal static void Run(string archive,string root,bool ablation=false){
        Directory.CreateDirectory(root);int pos=0;
        foreach(string c in Classes){
            string name=c+(ablation?"_GEN16":"_GEN14");string[] arms=ablation?["adaptive","capacity","combined"]:["CP-SAT","HiGHS","adaptive"];
            for(int j=0;j<3;j++){
                string arm=arms[(pos+j)%3],file=Path.Combine(root,name+"-"+arm+".json");
                var start=new ProcessStartInfo("dotnet"){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true};
                foreach(string a in new[]{typeof(GapBudgetStudy).Assembly.Location,"gap-budget-worker",archive,name,arm,file})start.ArgumentList.Add(a);
                var clock=Stopwatch.StartNew();using var proc=Process.Start(start)??throw new Exception("worker");
                var output=proc.StandardOutput.ReadToEndAsync();var error=proc.StandardError.ReadToEndAsync();
                bool exited=proc.WaitForExit(Math.Max(0,Budget-(int)clock.ElapsedMilliseconds));bool timeout=!exited;
                if(timeout){proc.Kill();proc.WaitForExit();}
                string stdout=output.GetAwaiter().GetResult(),stderr=error.GetAwaiter().GetResult();double ms=clock.Elapsed.TotalMilliseconds;
                if(stderr.Length>0)File.WriteAllText(file+".stderr.txt",stderr);
                if(timeout||ms>Budget||proc.ExitCode!=0){
                    Console.WriteLine(JsonSerializer.Serialize(new{name,arm,status=timeout||ms>Budget?"Timeout":"WorkerError",ms,exit=proc.ExitCode,accepted=false,output=stdout.Trim()}));
                }else{
                    using var doc=JsonDocument.Parse(stdout);var e=doc.RootElement;
                    bool admitted=e.GetProperty("admitted").GetBoolean();
                    if(admitted&&!File.Exists(file))throw new Exception("missing evidence");
                    Console.WriteLine(JsonSerializer.Serialize(new{name,arm,status=e.GetProperty("status").GetString(),ms,accepted=admitted,detail=e}));
                }
            }
            pos++;
        }
    }
    internal static void Replay(string archive,string root,string raw){
        using var zip=ZipFile.OpenRead(archive);int count=0,formal=0,fixes=0,reject=0;
        foreach(string l in File.ReadLines(raw)){
            using var doc=JsonDocument.Parse(l);var a=doc.RootElement;if(!a.GetProperty("accepted").GetBoolean())continue;
            string name=a.GetProperty("name").GetString()!,arm=a.GetProperty("arm").GetString()!;
            var e=JsonSerializer.Deserialize<GapBudgetEvidence>(File.ReadAllBytes(Path.Combine(root,name+"-"+arm+".json")),CertifiedQuotient.Json)!;
            if(e.Name!=name||e.Arm!=arm)throw new Exception("record identity");Verify(zip,e);count++;
            if(e.Assurance=="ProvenOptimal")formal++;fixes+=e.Combined?.Excluded.Length??e.Fix?.Excluded.Length??0;
            if(e.X!=null){var x=e.X.ToArray();x[0]=2;bool ok=false;try{Verify(zip,e with{X=x});}catch{ok=true;}if(!ok)throw new Exception("tamper");reject++;}
        }
        Console.WriteLine(JsonSerializer.Serialize(new{count,formal,fixes,reject,valid=true}));
    }
}
