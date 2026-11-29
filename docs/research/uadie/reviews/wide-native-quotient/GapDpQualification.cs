using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Google.OrTools.Sat;
internal record DpHistory(int H,string Family,string Split,int R,int T,IntegralMatrix Old,GapTreeProof Prior,IntegralMatrix[] Models);
internal record DpEvidence(string Digest,string Stage,long[] Witness,long Lower,long Upper,GapCapacityCertificate Cap,GapTreeProof? Tree=null,GapRevisionReceipt? Receipt=null,GapDpProof? Dp=null,GapDpBranchProof? Branch=null,string? Native=null);
internal static class GapDpQualification
{
    internal static void Generate(string dir){
        Directory.CreateDirectory(dir);
        for(int h=0;h<24;h++){
            int f=h/6,r=f==3?4:3,t=f==0?12:f==2?32:20;
            var m=GapCertifiedTree.Model(4680101+h,r,t);
            if(f==2)for(int i=0;i<r;i++)m.Rows[i]=m.Rows[i] with{U=80+i};
            if(f==3)for(int i=0;i<r;i++)m.Rows[i]=m.Rows[i] with{U=12+(h+i)%9};
            var b=GapBound.Produce(m,r,t);var x=GapPrimal.Construct(m,r,t,b,true);
            var prior=GapCertifiedTree.Solve(m,GapCombined.Produce(m,GapCapacityBound.Produce(m,b),x),8192);GapCertifiedTree.Verify(m,prior);
            var models=Enumerable.Range(0,4).Select(mode=>GapRevisionTransport.Revision(m,r,t,mode,prior.Witness)).ToArray();
            var history=new DpHistory(h,new[]{"3x12","3x20","3x32-wide","4x20-tight"}[f],h%6<2?"dev":"holdout",r,t,m,prior,models);
            File.WriteAllBytes(Path.Combine(dir,h+".json"),JsonSerializer.SerializeToUtf8Bytes(history,CertifiedQuotient.Json));
        }
    }
    internal static bool Verify(IntegralMatrix m,DpEvidence e,GapReplaySession? session,Func<bool>? stop=null){
        if(e.Digest!=MatrixAdmission.Digest(m)||MatrixAdmission.Value(m,e.Witness)!=e.Lower)throw new Exception("witness binding");
        long u=GapCapacityBound.Verify(m,e.Cap);
        if(e.Tree!=null){try{u=Math.Min(u,GapCertifiedTree.Verify(m,e.Tree,stop));}catch(OperationCanceledException){return false;}}
        if(e.Receipt!=null)u=Math.Min(u,(session??throw new Exception("missing session")).Verify(m,e.Receipt));
        if(e.Dp!=null){if(!GapCapacityDp.Verify(m,e.Dp,stop))return false;u=Math.Min(u,e.Dp.Value);}
        if(e.Branch!=null){try{u=Math.Min(u,GapDpTree.Verify(m,e.Branch,stop));}catch(OperationCanceledException){return false;}}
        if(e.Upper!=u||e.Lower>u)throw new Exception("interval");
        return true;
    }
    private static NetworkDecision Cp(IntegralMatrix m,Func<double> remaining){
        var cp=new CpModel();var x=Enumerable.Range(0,m.N).Select(i=>cp.NewIntVar(m.Lower[i],m.Upper[i],"x"+i)).ToArray();
        foreach(var row in m.Rows)cp.AddLinearConstraint(LinearExpr.WeightedSum(row.Index.Select(i=>x[i]),row.Coeff),row.L,row.U);
        cp.Minimize(LinearExpr.WeightedSum(x,MatrixAdmission.MinCost(m)));
        double seconds=remaining();if(seconds<=0)return new("Unknown",null,null,null,null);
        using var solver=new CpSolver{StringParameters="num_search_workers:1 random_seed:1320101 max_time_in_seconds:"+seconds.ToString("F6",CultureInfo.InvariantCulture)};
        var status=solver.Solve(cp);
        if(status is not(CpSolverStatus.Optimal or CpSolverStatus.Feasible))return new(status.ToString(),null,null,null,null);
        var bits=x.Select(v=>solver.Value(v)).ToArray();return new(status.ToString(),-MatrixAdmission.Value(m,bits),bits,null,null);
    }
    // Source has already passed strict GAP admission. Infeasibility is a normal
    // revision outcome, not an exceptional worker failure.
    internal static bool TryWitness(IntegralMatrix m,long[] x,out long value){
        value=0;if(x.Length!=m.N)return false;Int128 sum=m.Offset;
        for(int i=0;i<m.N;i++){if(x[i]<m.Lower[i]||x[i]>m.Upper[i])return false;sum+=(Int128)m.Cost[i]*x[i];}
        foreach(var row in m.Rows){Int128 use=0;for(int k=0;k<row.Index.Length;k++)use+=(Int128)row.Coeff[k]*x[row.Index[k]];if(use<row.L||use>row.U)return false;}
        value=checked((long)sum);return true;
    }
    internal static void Worker(string source,string arm,string dir,int startIndex){
        var h=JsonSerializer.Deserialize<DpHistory>(File.ReadAllBytes(source),CertifiedQuotient.Json)!;GapReplaySession? session=null;
        bool telemetry=Environment.GetEnvironmentVariable("UADIE_DP_TELEMETRY")=="1";
        bool experimentalEarly=Environment.GetEnvironmentVariable("UADIE_DP_EARLY_EXPERIMENT")=="1";
        bool calibratedEarly=experimentalEarly&&Environment.GetEnvironmentVariable("UADIE_DP_CALIBRATED")=="1";
        void Signal(string line){if(telemetry){Console.WriteLine(line);Console.Out.Flush();}}
        Signal("ready");
        for(int j=startIndex;j<4;j++){
            string? command=Console.ReadLine();
            var sw=Stopwatch.StartNew();
            bool negotiated=command?.StartsWith("go ",StringComparison.Ordinal)==true;
            int budget=1000;
            if(negotiated){
                if(!int.TryParse(command![3..],NumberStyles.None,CultureInfo.InvariantCulture,out budget)||budget<0||budget>1000)throw new ArgumentException("remaining budget");
            }else if(command!="go")return;
            // All local limits are offsets from receipt, bounded by the coordinator's
            // remaining outer budget. Parent still owns acceptance and hard timeout.
            int searchLimit=negotiated?Math.Max(0,budget-180):720;
            int verifyLimit=negotiated?Math.Max(0,budget-60):800;
            if(negotiated&&budget<100){Console.WriteLine("done insufficient-budget");Console.Out.Flush();continue;}
            var m=h.Models[j];int r=h.R,t=h.T;int serial=0;
            bool Stop()=>sw.ElapsedMilliseconds>=searchLimit;
            bool VerifyStop()=>sw.ElapsedMilliseconds>=verifyLimit;
            double Remaining()=>Math.Max(0,(searchLimit-sw.ElapsedMilliseconds)/1000d);
            DpEvidence? best=null;
            double verifyMs=0,saveMs=0;bool priorValid=false,transportAttempt=false,transportAccepted=false,dpAttempt=false,dpAccepted=false,dpBudgetRejected=false;long? initialGap=null,sessionGap=null;
            var decisions=new List<object>();var stages=new List<object>();
            void Stats()=>Signal("stats "+JsonSerializer.Serialize(new{budget,negotiated,searchLimit,verifyLimit,workerElapsedMs=sw.Elapsed.TotalMilliseconds,priorValid,transportAttempt,transportAccepted,dpAttempt,dpAccepted,dpBudgetRejected,initialGap,sessionGap,verifyMs,saveMs,experimentalEarly,calibratedEarly,decisions,stages}));
            bool Save(DpEvidence e){
                if(VerifyStop()||best!=null&&(e.Lower<best.Lower||e.Upper>best.Upper))return false;
                long started=Stopwatch.GetTimestamp();
                bool valid=Verify(m,e,session,VerifyStop);double vms=Stopwatch.GetElapsedTime(started).TotalMilliseconds;verifyMs+=vms;
                stages.Add(new{stage=e.Stage,kind="verify",ms=vms,valid,remaining=budget-sw.Elapsed.TotalMilliseconds});
                if(!valid||VerifyStop())return false;
                started=Stopwatch.GetTimestamp();
                string name=j+"-"+serial++ +".json";string tmp=Path.Combine(dir,name+".tmp"),final=Path.Combine(dir,name);
                var bytes=JsonSerializer.SerializeToUtf8Bytes(e,CertifiedQuotient.Json);
                using(var f=new FileStream(tmp,FileMode.CreateNew)){f.Write(bytes);f.Flush(true);}
                File.Move(tmp,final);double sms=Stopwatch.GetElapsedTime(started).TotalMilliseconds;saveMs+=sms;stages.Add(new{stage=e.Stage,kind="save",ms=sms,remaining=budget-sw.Elapsed.TotalMilliseconds});best=e;Console.WriteLine("saved "+name);Console.Out.Flush();return true;
            }
            var estimate=GapCapacityDp.Estimate(m,r,t);
            if(arm=="dp"&&estimate==null){Console.WriteLine("done rejected");Console.Out.Flush();continue;}
            var b=GapBound.Produce(m,r,t);var cap=GapCapacityBound.Produce(m,b);string digest=cap.Digest;
            if(arm is "cp" or "highs"){
                var native=arm=="cp"?Cp(m,Remaining):MatrixReference.Highs(m,Remaining);
                if(native.Flow!=null){long v=MatrixAdmission.Value(m,native.Flow);Save(new(digest,"native",native.Flow,v,cap.Upper,cap,Native:native.Status));}
                Console.WriteLine("done "+native.Status);Console.Out.Flush();continue;
            }
            var x=GapPrimal.Construct(m,r,t,b,true);
            priorValid=TryWitness(m,h.Prior.Witness,out long oldValue);
            if(arm!="dp"&&priorValid&&oldValue>MatrixAdmission.Value(m,x))x=h.Prior.Witness.ToArray();
            long l=MatrixAdmission.Value(m,x);
            Save(new(digest,"initial",x,l,cap.Upper,cap));initialGap=cap.Upper-l;
            bool earlyAttempted=false;
            if(negotiated&&j==startIndex&&budget<=500&&arm=="auto"&&best!=null&&best.Lower<best.Upper){
                double remaining=budget-sw.Elapsed.TotalMilliseconds;
                long available=Math.Max(0,searchLimit-20-sw.ElapsedMilliseconds);
                // Experimental cost model calibrated on h22/j1 and h23/j1, not a hard time guarantee.
                // Limit extrapolation to the observed transition/state envelope.
                double? produceEstimate=estimate==null?null:15+estimate.Transitions/150_000d;
                double? verifyEstimate=estimate==null?null:15+estimate.Transitions/100_000d;
                const double saveEstimate=30;
                bool calibratedFit=estimate!=null&&estimate.States<=116280&&estimate.Transitions<=11628000&&
                    produceEstimate<=available&&produceEstimate+verifyEstimate<=remaining-60&&
                    produceEstimate+verifyEstimate+saveEstimate<=remaining-20;
                bool choose=experimentalEarly&&estimate!=null&&!Stop()&&(calibratedEarly?calibratedFit:estimate.Transitions<=available*50_000L);
                decisions.Add(new{stage="early",states=estimate?.States,transitions=estimate?.Transitions,remaining,searchRemaining=available,choose,experimentalEarly,calibratedEarly,produceEstimate,verifyEstimate,saveEstimate,calibratedFit,gap=best.Upper-best.Lower});
                if(choose){
                    earlyAttempted=true;dpAttempt=true;long started=Stopwatch.GetTimestamp();
                    var direct=GapCapacityDp.Solve(m,r,t,Stop);
                    stages.Add(new{stage="dp-early",kind="produce",ms=Stopwatch.GetElapsedTime(started).TotalMilliseconds,complete=direct!=null,remaining=budget-sw.Elapsed.TotalMilliseconds});
                    if(direct!=null)dpAccepted=Save(new(digest,"dp-early",direct.Witness,direct.Value,direct.Value,cap,Dp:direct));
                }
            }
            if((best==null||best.Lower!=best.Upper)&&arm!="dp"&&!Stop()){
                transportAttempt=true;long started=Stopwatch.GetTimestamp();session??=new GapReplaySession(h.Old,h.Prior);
                var receipt=session.Produce(m,cap,x);stages.Add(new{stage="session",kind="produce",ms=Stopwatch.GetElapsedTime(started).TotalMilliseconds,complete=receipt!=null,remaining=budget-sw.Elapsed.TotalMilliseconds});
                if(receipt!=null){transportAccepted=Save(new(digest,"session",x,l,receipt.Upper,cap,Receipt:receipt));sessionGap=receipt.Upper-l;}
            }
            if((best==null||best.Lower!=best.Upper)&&!Stop()){
                if(!earlyAttempted&&(arm=="dp"||arm=="auto"&&estimate!=null)){
                    // Budget both producer and independent replay. Conservative scheduling
                    // estimate is not a time guarantee; both paths retain stop checks.
                    long slots=estimate?.Transitions??long.MaxValue;
                    long remaining=Math.Max(0,searchLimit-20-sw.ElapsedMilliseconds);
                    decisions.Add(new{stage="late",states=estimate?.States,transitions=estimate?.Transitions,remaining=budget-sw.Elapsed.TotalMilliseconds,searchRemaining=remaining,choose=estimate!=null&&slots<=remaining*25_000L,gap=best==null?(long?)null:best.Upper-best.Lower});
                    if(estimate!=null&&slots<=remaining*25_000L){
                        dpAttempt=true;long started=Stopwatch.GetTimestamp();var q=GapCapacityDp.Solve(m,r,t,Stop);stages.Add(new{stage="dp",kind="produce",ms=Stopwatch.GetElapsedTime(started).TotalMilliseconds,complete=q!=null,remaining=budget-sw.Elapsed.TotalMilliseconds});
                        if(q!=null)dpAccepted=Save(new(digest,"dp",q.Witness,q.Value,q.Value,cap,Dp:q));
                    }else dpBudgetRejected=true;
                }
                if(arm!="dp"&&(best==null||best.Lower!=best.Upper)&&!Stop()){
                    var f=GapCombined.Produce(m,cap,best?.Witness??x);
                    var receipt=best?.Receipt;long priorUpper=best?.Upper??cap.Upper;
                    if(arm=="auto"){
                        long started=Stopwatch.GetTimestamp();var q=GapDpTree.Solve(m,f,8192,Stop);var tree=q.Tree;stages.Add(new{stage="branch",kind="produce",ms=Stopwatch.GetElapsedTime(started).TotalMilliseconds,remaining=budget-sw.Elapsed.TotalMilliseconds});
                        Save(new(digest,"branch",tree.Witness,tree.Lower,Math.Min(priorUpper,tree.Upper),cap,Receipt:receipt,Branch:q));
                    }else{
                        var q=GapCertifiedTree.Solve(m,f,8192,Stop);
                        Save(new(digest,"tree",q.Witness,q.Lower,Math.Min(priorUpper,q.Upper),cap,Tree:q,Receipt:receipt));
                    }
                }
            }
            Stats();Console.WriteLine("done "+(estimate==null?"root-rejected":"complete"));Console.Out.Flush();
        }
    }
    internal static void Replay(string root){
        int count=0,formal=0,feasible=0,dp=0,branch=0;
        foreach(string line in File.ReadLines(Path.Combine(root,"outcomes.jsonl"))){
            using var doc=JsonDocument.Parse(line);var e=doc.RootElement;
            int h=e.GetProperty("h").GetInt32(),j=e.GetProperty("j").GetInt32();string arm=e.GetProperty("arm").GetString()!;
            var history=JsonSerializer.Deserialize<DpHistory>(File.ReadAllBytes(Path.Combine(root,"histories",h+".json")),CertifiedQuotient.Json)!;
            var session=arm is "current" or "auto"?new GapReplaySession(history.Old,history.Prior):null;
            var paths=e.GetProperty("accepted");DpEvidence? prior=null;
            foreach(var a in paths.EnumerateArray()){
                string name=a.GetProperty("name").GetString()!;
                var p=JsonSerializer.Deserialize<DpEvidence>(File.ReadAllBytes(Path.Combine(root,"runs",h+"-"+arm,name)),CertifiedQuotient.Json)!;
                if(!Verify(history.Models[j],p,session))throw new Exception("replay");
                if(prior!=null&&(prior.Lower>p.Lower||prior.Upper<p.Upper))throw new Exception("regression");
                prior=p;count++;
            }
            if(prior!=null){feasible++;if(prior.Lower==prior.Upper)formal++;if(prior.Dp!=null)dp++;if(prior.Branch!=null)branch++;}
        }
        Console.WriteLine(JsonSerializer.Serialize(new{checkpoints=count,feasible,formal,dp,branch,valid=true}));
    }
}
