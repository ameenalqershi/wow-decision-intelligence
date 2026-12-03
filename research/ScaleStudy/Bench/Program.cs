using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ScaleBench;
using WowDi.Dml.Binding;
using WowDi.Dml.Semantics;
using WowDi.Research.Certificates;
using WowDi.Research.Sparse;
using WowDi.Solver.Contracts;
using WowDi.Udir;
using WowDi.Verification.Independent;

// Modes (each prints one "RESULT {json}" line):
//   compare <n>                         UDIR reference vs sparse on an n-item 5-row knapsack (old vs new structure)
//   scale <nnz> <solve 0|1> <limit s>   lot sizing at a target nonzero count: build/encode/verify[/solve/certify]
//   vars <vars> <solve 0|1> <limit s>   lot sizing at a target variable count
//   mps <file> <reference|none> <limit s>
var mode=args.ElementAtOrDefault(0);
var res=mode switch
{
    "compare"=>Bench.Compare(int.Parse(args[1],CultureInfo.InvariantCulture)),
    "scale"=>Bench.Scale(LotSizing.ForNonzeros(long.Parse(args[1],CultureInfo.InvariantCulture)),args[2]=="1",double.Parse(args[3],CultureInfo.InvariantCulture),"nnz="+args[1]),
    "vars"=>Bench.Scale(((int)(long.Parse(args[1],CultureInfo.InvariantCulture)/3/20),20),args[2]=="1",double.Parse(args[3],CultureInfo.InvariantCulture),"vars="+args[1]),
    "mps"=>Bench.MpsRun(args[1],args[2],double.Parse(args[3],CultureInfo.InvariantCulture)),
    "irq"=>Bench.Interrupt(long.Parse(args[1],CultureInfo.InvariantCulture),double.Parse(args[2],CultureInfo.InvariantCulture)),
    "exactlp"=>Bench.ExactLpRun(args[1],args[2],double.Parse(args[3],CultureInfo.InvariantCulture)),
    "repair"=>Bench.RepairRun(args[1],args[2],double.Parse(args[3],CultureInfo.InvariantCulture)),
    "bigm"=>Bench.BigMStudy(int.Parse(args[1],CultureInfo.InvariantCulture),int.Parse(args[2],CultureInfo.InvariantCulture),args[3]),
    "testmodels"=>Bench.TestModels(args[1]),
    "plant-select"=>Bench.PlantSelect(int.Parse(args[1],CultureInfo.InvariantCulture),double.Parse(args[2],CultureInfo.InvariantCulture),args[3],int.Parse(args[4],CultureInfo.InvariantCulture)),
    "incremental"=>Bench.IncrementalRun(long.Parse(args[1],CultureInfo.InvariantCulture),double.Parse(args[2],CultureInfo.InvariantCulture)),
    "plantgap8"=>Bench.PlantGapP8(args[1],double.Parse(args[2],CultureInfo.InvariantCulture),int.Parse(args[3],CultureInfo.InvariantCulture),int.Parse(args[4],CultureInfo.InvariantCulture)),
    "plantcuts"=>Bench.PlantCutsRun(args[1],double.Parse(args[2],CultureInfo.InvariantCulture),int.Parse(args[3],CultureInfo.InvariantCulture),int.Parse(args[4],CultureInfo.InvariantCulture)),
    "replan"=>Bench.Replan(args[1],double.Parse(args[2],CultureInfo.InvariantCulture),int.Parse(args[3],CultureInfo.InvariantCulture),int.Parse(args[4],CultureInfo.InvariantCulture)),
    "plant2"=>Bench.Plant2(args[1],double.Parse(args[2],CultureInfo.InvariantCulture),int.Parse(args[3],CultureInfo.InvariantCulture),int.Parse(args[4],CultureInfo.InvariantCulture),args[5]=="budgets"),
    "plant"=>Bench.Plant(args[1],double.Parse(args[2],CultureInfo.InvariantCulture),args.Length>3?int.Parse(args[3],CultureInfo.InvariantCulture):30,args.Length>4?int.Parse(args[4],CultureInfo.InvariantCulture):1),
    "xcheck"=>Bench.XCheck(args[1],args[2]),
    "hardkill"=>Bench.HardKill(long.Parse(args[1],CultureInfo.InvariantCulture),double.Parse(args[2],CultureInfo.InvariantCulture),double.Parse(args[3],CultureInfo.InvariantCulture),args.Length>4?double.Parse(args[4],CultureInfo.InvariantCulture):-1),
    "childsolve"=>Bench.ChildSolve(long.Parse(args[1],CultureInfo.InvariantCulture),double.Parse(args[2],CultureInfo.InvariantCulture),args[3],double.Parse(args[4],CultureInfo.InvariantCulture)),
    "vipr"=>Bench.ViprRun(args[1],args[2],double.Parse(args[3],CultureInfo.InvariantCulture)),
    "lagrange"=>Bench.Lagrange(long.Parse(args[1],CultureInfo.InvariantCulture),int.Parse(args[2],CultureInfo.InvariantCulture),args.Length>3?int.Parse(args[3],CultureInfo.InvariantCulture):20,args.Length>4?int.Parse(args[4],CultureInfo.InvariantCulture):42),
    _=>throw new ArgumentException("mode")
};
Console.WriteLine("RESULT "+JsonSerializer.Serialize(res,new JsonSerializerOptions{NumberHandling=System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals}));
return 0;

static class Bench
{
    static readonly Stopwatch Clock=new();
    static double T(Action a){Clock.Restart();a();return Math.Round(Clock.Elapsed.TotalMilliseconds,1);}
    static long Heap()=>GC.GetTotalMemory(false);
    static Dictionary<string,object?> Mem(Dictionary<string,object?> d)
    {
        d["peakWorkingSetMB"]=Process.GetCurrentProcess().PeakWorkingSet64>>20;
        d["allocatedMB"]=GC.GetTotalAllocatedBytes()>>20;
        d["heapMB"]=Heap()>>20;
        return d;
    }

    // ------------------------------------------------------------------ old (UDIR) vs new (sparse) at sizes UDIR can hold
    public static Dictionary<string,object?> Compare(int n)
    {
        var r=new Random(1);int m=5;
        var w=Enumerable.Range(0,m).Select(_=>Enumerable.Range(0,n).Select(_=>r.Next(1,101)).ToArray()).ToArray();
        var p=Enumerable.Range(0,n).Select(j=>w.Sum(row=>row[j])/m+r.Next(1,21)).ToArray();
        var cap=w.Select(row=>row.Sum()/2).ToArray();
        var x=new long[n];for(int j=0;j<n;j+=3)x[j]=1; // feasible: every third item (load ~1/3 < 1/2)
        var d=new Dictionary<string,object?>{["mode"]="compare",["n"]=n,["nonzeros"]=n*m+n};
        // old: DML -> UDIR -> OriginalVerifier
        string Sum(int[] c){string Tree(int lo,int hi)=>hi-lo==1?$"{c[lo]}*x{lo}":"("+Tree(lo,(lo+hi)/2)+" + "+Tree((lo+hi)/2,hi)+")";return Tree(0,c.Length);}
        var text=new StringBuilder("problem P { ");
        for(int j=0;j<n;j++)text.Append(CultureInfo.InvariantCulture,$"decision x{j} : Int in [0,1]; ");
        for(int i=0;i<m;i++)text.Append(CultureInfo.InvariantCulture,$"constraint r{i} : {Sum(w[i])} <= {cap[i]}; ");
        text.Append("maximize goal priority 1 : ").Append(Sum(p)).Append("; }");
        var catalog=Encoding.UTF8.GetBytes("""{"units":[{"symbol":"minute","dimension":"time","scale":"1"}],"currencies":[],"calendars":["shift"]}""");
        var units=new MeasurementSemantics([new("minute","time","1")],[],["shift"]);
        DmlCompilation? cc=null;string? diag=null;
        d["udirCompileMs"]=T(()=>
        {
            var bound=DmlBinder.Bind("s",Encoding.UTF8.GetBytes(text.ToString()),new BindingContext());
            if(!bound.Accepted){diag=bound.Diagnostic?.Code;return;}
            var c=DmlCompiler.Compile(bound.Document!,new("t","m","r",new("shift","UTC","2026-01-01T00:00:00Z","minute"),units,
                [Convert.ToHexStringLower(SHA256.HashData(catalog))],[],["integer.linear"]));
            if(c.Accepted)cc=c.Compilation;else diag=c.Diagnostic?.Code;
        });
        d["udirDiagnostic"]=diag;
        if(cc is not null)
        {
            var doc=cc.Original;var model=doc.Model;byte[] env=[];
            d["udirEnvelopeBytes"]=(env=doc.Write()).Length;d["udirBytesPerNnz"]=Math.Round(env.Length/(double)(n*m+n),1);
            var ids=Enumerable.Range(0,n).Select(j=>model.Symbols.Single(s=>s.Role==SymbolRole.Variable&&(s.Id=="x"+j||s.Id.EndsWith(".x"+j,StringComparison.Ordinal))).Id).ToArray();
            var value=Enumerable.Range(0,n).Sum(j=>(long)p[j]*x[j]).ToString(CultureInfo.InvariantCulture);
            var scope=new VerificationScope(model.TenantId,model.ModelId,model.RevisionId,"run",Convert.ToHexStringLower(SHA256.HashData(env)));
            var result=new SolverResult(model.TenantId,model.ModelId,model.RevisionId,"run",new("ref","1","rid"),MathematicalStatus.Feasible,Termination.Completed,
                Enumerable.Range(0,n).ToImmutableDictionary(j=>ids[j],j=>x[j].ToString(CultureInfo.InvariantCulture),StringComparer.Ordinal),
                [new(model.Objectives[0].Id,value,null,"0","0")],null,new(null,null,null));
            var facts=cc.GeneratedInputs[cc.FactsDigest].ToArray();
            VerificationReport? rep=null;
            d["udirVerifyMs"]=T(()=>rep=OriginalVerifier.Check(doc,units,scope,result,facts));
            d["udirAccepted"]=rep!.Accepted;
        }
        // new: sparse
        SparseModel sm=null!;
        d["sparseBuildMs"]=T(()=>
        {
            var b=new SparseBuilder("knap",true);
            for(int j=0;j<n;j++)b.AddColumn(0,1,true,p[j]);
            var cols=Enumerable.Range(0,n).ToArray();
            for(int i=0;i<m;i++)b.AddRow(cols,w[i].Select(v=>(long)v).ToArray(),null,cap[i]);
            sm=b.Build();
        });
        (byte[] Bytes,string Sha) enc=default;
        d["sparseEncodeMs"]=T(()=>enc=SparseCodec.Encode(sm));
        d["sparseBytes"]=enc.Bytes.Length;d["sparseBytesPerNnz"]=Math.Round(enc.Bytes.Length/(double)(n*m+n),1);
        SparseCheck? chk=null;
        d["sparseVerifyMs"]=T(()=>chk=SparseVerifier.Check(sm,x,1));
        d["sparseFeasible"]=chk!.ExactFeasible;
        d["objectiveAgrees"]=cc is null?null:chk.Objective==Q.Of(Enumerable.Range(0,n).Sum(j=>(long)p[j]*x[j]));
        return Mem(d);
    }

    // ------------------------------------------------------------------ scale ladder on the new structure
    public static Dictionary<string,object?> Scale((int P,int T) size,bool solve,double limit,string label)
    {
        var d=new Dictionary<string,object?>{["mode"]="scale",["target"]=label,["products"]=size.P,["periods"]=size.T,["resources"]=2};
        LotSizing.Instance inst=null!;
        d["buildMs"]=T(()=>inst=LotSizing.Build(size.P,size.T,2,42));
        var m=inst.Model;
        d["columns"]=m.Columns;d["rows"]=m.Rows;d["nonzeros"]=m.Nonzeros;d["distinctValues"]=m.Pool.Length;
        d["heapAfterBuildMB"]=Heap()>>20;
        d["validateMs"]=T(()=>m.Validate());
        (byte[] Bytes,string Sha) enc=default;
        d["encodeHashMs"]=T(()=>enc=SparseCodec.Encode(m));
        d["encodedMB"]=Math.Round(enc.Bytes.Length/1048576.0,2);d["bytesPerNnz"]=Math.Round(enc.Bytes.Length/(double)m.Nonzeros,2);
        d["sha256"]=enc.Sha;
        SparseModel back=null!;
        d["decodeValidateMs"]=T(()=>back=SparseCodec.Decode(enc.Bytes));
        d["roundTripDigestEqual"]=SparseCodec.Encode(back).Sha256==enc.Sha;
        enc=default;back=null!;GC.Collect();
        d["transposeMs"]=T(()=>m.Transpose());
        SparseCheck? c1=null,c2=null,bad=null;
        d["verify1ThreadMs"]=T(()=>c1=SparseVerifier.Check(m,inst.Feasible,1));
        d["verify2ThreadsMs"]=T(()=>c2=SparseVerifier.Check(m,inst.Feasible,2));
        d["feasibleVerified"]=c1!.ExactFeasible&&c2!.ExactFeasible&&c1.Objective==c2.Objective;
        d["fastPathRows"]=c1.FastPathRows;d["exactPathRows"]=c1.ExactPathRows;
        d["objectiveOfConstructedPlan"]=c1.Objective.ToString();
        var mutated=(long[])inst.Feasible.Clone();int victim=3*(size.P*size.T/2);mutated[victim]+=1; // break one balance row
        d["verifyMutatedMs"]=T(()=>bad=SparseVerifier.Check(m,mutated,2));
        d["mutationDetected"]=!bad!.ExactFeasible&&bad.ViolatedRows>=1;
        d["mutationFirstRow"]=bad.FirstViolatedRow;
        if(solve)Solve(m,limit,d,inst.Feasible);
        return Mem(d);
    }

    static void Solve(SparseModel m,double limit,Dictionary<string,object?> d,long[]? known)
    {
        // LP relaxation: duals -> exact safe bound (valid for the MILP); then MILP incumbent -> exact verification -> certified gap.
        var lp=HighsBridge.Solve(m,true,limit,2);
        d["lpStatus"]=lp.Status;d["lpSeconds"]=Math.Round(lp.Seconds,2);d["lpObjective"]=lp.Objective;
        BoundCertificate? cert=null;
        if(lp.RowDual is {} y)
        {
            var yq=y.Select(v=>Q.FromDouble(double.IsFinite(v)?v:0)).ToArray();var neg=yq.Select(v=>-v).ToArray();
            d["certificateMs"]=T(()=>cert=SafeBound.Cleaned(m,y));
            d["certifiedBound"]=cert!.Bound?.ToDouble();d["boundIntegerRounded"]=cert.IntegerRounded;
            if(cert.Bound is {} cb&&lp.Objective is {} lo)d["lpObjectiveMinusCertifiedBound"]=Math.Abs(lo-cb.ToDouble());
        }
        if(lp.X is {} xl){var ch=SparseVerifier.Check(m,xl,2);d["lpPointMaxRowViolation"]=ch.MaxRowViolation.ToDouble();d["lpPointExactFeasible"]=ch.ExactFeasible;}
        if(!m.Integer.Any(b=>b))return;
        var mip=HighsBridge.Solve(m,false,limit,2);
        d["mipStatus"]=mip.Status;d["mipSeconds"]=Math.Round(mip.Seconds,2);d["mipObjective"]=mip.Objective;d["mipSolverDualBound"]=mip.DualBound;
        if(mip.X is {} raw)
        {
            // Raw floating point first (honest: binary64 values are rarely exactly feasible), then the integer-rounded point:
            // integer columns rounded to the nearest integer, continuous columns kept exact. Only the exact check decides.
            var rawCheck=SparseVerifier.Check(m,raw,2);
            d["mipRawExactFeasible"]=rawCheck.ExactFeasible;d["mipRawMaxRowViolation"]=rawCheck.MaxRowViolation.ToDouble();
            d["mipRawMaxColumnViolation"]=rawCheck.MaxColumnViolation.ToDouble();
            var x=raw.Select((v,j)=>m.Integer[j]?Math.Round(v):v).ToArray();
            SparseCheck? ch=null;
            d["mipVerifyMs"]=T(()=>ch=SparseVerifier.Check(m,x,2));
            d["mipExactFeasible"]=ch!.ExactFeasible;d["mipMaxRowViolation"]=ch.MaxRowViolation.ToDouble();
            d["mipMaxColumnViolation"]=ch.MaxColumnViolation.ToDouble();d["mipVerifiedObjective"]=ch.Objective.ToString();
            d["mipToleranceFeasible1e-6"]=SparseVerifier.WithinTolerance(ch,Q.Parse("1e-6"));
            if(ch.ExactFeasible&&cert is not null)
            {
                var a=SafeBound.Assess(m,ch.Objective,cert);
                d["certifiedStatus"]=a.Status.ToString();d["certifiedGap"]=a.AbsoluteGap?.ToDouble();
                d["certifiedRelativeGap"]=a.AbsoluteGap is {} g?Math.Round(g.ToDouble()/Math.Max(1,Math.Abs(ch.Objective.ToDouble())),6):null;
            }
        }
    }

    // ------------------------------------------------------------------ Lagrangian decomposition (solve at scale, certified bound)
    public static Dictionary<string,object?> Lagrange(long nnz,int iterations,int periods,int seed=42)
    {
        var (P,_)=LotSizing.ForNonzeros(nnz);P=(int)Math.Max(1,nnz/9/periods);
        var d=new Dictionary<string,object?>{["mode"]="lagrange",["targetNnz"]=nnz,["products"]=P,["periods"]=periods,["resources"]=2,["seed"]=seed};
        WowDi.Research.Decomposition.LotSizingData data=null!;SparseModel m=null!;
        d["generateMs"]=T(()=>data=WowDi.Research.Decomposition.LotSizingData.Generate(P,periods,2,seed));
        d["buildMs"]=T(()=>m=data.BuildModel());
        d["columns"]=m.Columns;d["rows"]=m.Rows;d["nonzeros"]=m.Nonzeros;
        WowDi.Research.Decomposition.LagrangianLotSizing.Result r=null!;
        d["lagrangeMs"]=T(()=>r=WowDi.Research.Decomposition.LagrangianLotSizing.Run(data,iterations,2));
        d["iterations"]=r.Iterations;d["searchSeconds"]=Math.Round(r.Seconds,2);d["certifySeconds"]=Math.Round(r.CertifySeconds,2);
        d["certificatesValid"]=r.CertificateValid;d["certifiedLowerBound"]=r.CertifiedBound;d["upperBound"]=r.UpperBound;
        d["lotForLotCost"]=r.LotForLotCost;d["gap"]=Math.Round(r.Gap,6);
        d["savingVsLotForLot"]=Math.Round(1-(double)r.UpperBound/r.LotForLotCost,6);
        // the plan is accepted only after the independent exact verifier passes it on the ORIGINAL sparse model
        long[] x=null!;SparseCheck? ch=null;
        d["assignmentMs"]=T(()=>x=data.Assignment(r.BestPlan));
        d["verifyMs"]=T(()=>ch=SparseVerifier.Check(m,x,2));
        d["planExactFeasible"]=ch!.ExactFeasible;d["verifiedObjective"]=ch.Objective.ToString();
        d["verifiedEqualsReported"]=ch.Objective==Q.Of(r.UpperBound);
        d["boundBelowVerified"]=Q.Parse(r.CertifiedBound)<=ch.Objective;
        d["trace"]=r.Trace.Where((_,i)=>i%10==0||i==r.Trace.Count-1).Select(t=>new[]{t.Iter,Math.Round(t.Bound,1),t.Ub}).ToArray();
        return Mem(d);
    }

    // ------------------------------------------------------------------ HiGHS time-limit overrun: time_limit alone vs native interrupt
    public static Dictionary<string,object?> Interrupt(long nnz,double limit)
    {
        var (P,T)=LotSizing.ForNonzeros(nnz);
        var m=WowDi.Research.Decomposition.LotSizingData.Generate(P,T,2,42).BuildModel();
        var d=new Dictionary<string,object?>{["mode"]="irq",["nonzeros"]=m.Nonzeros,["limitSeconds"]=limit};
        var plain=HighsBridge.Solve(m,false,limit,2);
        d["plainSeconds"]=Math.Round(plain.Seconds,2);d["plainStatus"]=plain.Status;d["plainHasIncumbent"]=plain.X is not null;d["plainObjective"]=plain.Objective;
        var irq=HighsBridge.Solve(m,false,limit,2,interruptAt:limit);
        d["irqSeconds"]=Math.Round(irq.Seconds,2);d["irqStatus"]=irq.Status;d["irqHasIncumbent"]=irq.X is not null;d["irqObjective"]=irq.Objective;
        d["irqActive"]=irq.InterruptActive;d["irqCallbacks"]=irq.InterruptCalls;d["irqInterrupts"]=irq.Interrupts;
        if(irq.X is {} x){var c=SparseVerifier.Check(m,x.Select((v,j)=>m.Integer[j]?Math.Round(v):v).ToArray(),2);d["irqIncumbentExactFeasible"]=c.ExactFeasible;}
        return Mem(d);
    }

    // ------------------------------------------------------------------ exact LP proofs and exact repair of mixed incumbents (SoPlex oracle)
    static string Soplex=>Environment.GetEnvironmentVariable("WOWDI_SOPLEX")??"/root/wow-di-tools/install/bin/soplex";
    static string Work=>Environment.GetEnvironmentVariable("WOWDI_WORK")??Path.Combine(Path.GetTempPath(),"wowdi-exact");

    public static Dictionary<string,object?> ExactLpRun(string file,string reference,double limit)
    {
        var m=Mps.Read(file);
        var d=new Dictionary<string,object?>{["mode"]="exactlp",["instance"]=Path.GetFileName(file),["reference"]=reference,
            ["columns"]=m.Columns,["rows"]=m.Rows,["nonzeros"]=m.Nonzeros};
        var (status,obj,bound,secs)=ExactLp.ProveLp(Soplex,m,Work,limit);
        d["status"]=status;d["seconds"]=Math.Round(secs,2);
        d["exactObjective"]=obj?.ToString();d["exactObjectiveDecimal"]=obj?.ToDouble();d["certifiedBound"]=bound?.ToDouble();
        if(obj is {} o&&double.TryParse(reference,NumberStyles.Float,CultureInfo.InvariantCulture,out var rv))
            d["relativeDifferenceToReference"]=Math.Abs(o.ToDouble()-rv)/Math.Max(1,Math.Abs(rv));
        return Mem(d);
    }

    // ------------------------------------------------------------------ SCIP exact + VIPR certificate, independently checked
    static string Tools=>Environment.GetEnvironmentVariable("WOWDI_TOOLS")??"/root/wow-di-tools";
    static (int Code,string Out,double Secs,long RssKb) Exec(string exe,string arguments,string cwd,double limitSeconds)
    {
        // Linux: /usr/bin/time reports the child's peak RSS. Elsewhere (Windows): run directly and sample the peak working set.
        bool linux=OperatingSystem.IsLinux();
        var psi=linux?new ProcessStartInfo("/usr/bin/time",$"-f __RSS__%M {exe} {arguments}"):new ProcessStartInfo(exe,arguments);
        psi.WorkingDirectory=cwd;psi.RedirectStandardOutput=true;psi.RedirectStandardError=true;psi.UseShellExecute=false;
        var lib=Path.Combine(Tools,"install/lib");
        if(linux)psi.Environment["LD_LIBRARY_PATH"]=lib;
        else psi.Environment["PATH"]=Path.Combine(Tools,"install","bin")+Path.PathSeparator+lib+Path.PathSeparator+Environment.GetEnvironmentVariable("PATH");
        var sw=Stopwatch.StartNew();using var pr=Process.Start(psi)!;
        var o=pr.StandardOutput.ReadToEndAsync();var e=pr.StandardError.ReadToEndAsync();long peak=0;
        while(!pr.WaitForExit(200))
        {
            try{pr.Refresh();peak=Math.Max(peak,pr.PeakWorkingSet64);}catch(InvalidOperationException){}
            if(sw.Elapsed.TotalSeconds>limitSeconds){pr.Kill(entireProcessTree:true);pr.WaitForExit();break;}
        }
        pr.WaitForExit();
        // a detached grandchild can keep our pipes open after the kill: never wait for its output without a limit
        if(!Task.WaitAll([o,e],TimeSpan.FromSeconds(15)))return (-9,(o.IsCompleted?o.Result:"")+(e.IsCompleted?e.Result:"")+"\n[output pipes held open after exit/kill: abandoned]",sw.Elapsed.TotalSeconds,peak/1024);
        var all=o.Result+e.Result;long rss=peak/1024;
        var ix=all.LastIndexOf("__RSS__",StringComparison.Ordinal);if(ix>=0)long.TryParse(all[(ix+7)..].Trim().Split('\n')[0],out rss);
        return (pr.ExitCode,all,sw.Elapsed.TotalSeconds,rss);
    }

    // ------------------------------------------------------------------ hard process boundary + progressively journaled incumbents
    /// <summary>Child: solve lot sizing with HiGHS; every improving incumbent is written atomically (tmp + rename) to the journal.
    /// interruptAt &lt; 0 disables the native interrupt (to exercise the kill path deliberately).</summary>
    static SparseModel LotModel(long nnz){var (P,T)=LotSizing.ForNonzeros(nnz);return WowDi.Research.Decomposition.LotSizingData.Generate(P,T,2,42).BuildModel();}

    public static Dictionary<string,object?> ChildSolve(long nnz,double limit,string journal,double interruptAt)
    {
        var m=LotModel(nnz);var tmp=journal+".tmp";int written=0;
        void Save(double obj,double[] x)
        {
            using(var w=new StreamWriter(tmp,false)){w.Write(obj.ToString("R",CultureInfo.InvariantCulture));foreach(var v in x){w.Write(' ');w.Write(v.ToString("R",CultureInfo.InvariantCulture));}w.WriteLine();w.Flush();}
            File.Move(tmp,journal,overwrite:true);written++;
        }
        var r=HighsBridge.Solve(m,false,limit,2,interruptAt>=0?interruptAt:1e7,Save);
        if(r.X is {} fx)Save(r.Objective??double.NaN,fx);
        return new(){["status"]=r.Status,["seconds"]=r.Seconds,["journaled"]=written};
    }

    public static Dictionary<string,object?> HardKill(long nnz,double limit,double grace,double interruptAt)
    {
        var journal=Path.Combine(Work,$"journal-{Environment.ProcessId}.txt");Directory.CreateDirectory(Work);File.Delete(journal);
        var self=Environment.GetCommandLineArgs()[0];
        var psi=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var a in new[]{self,"childsolve",nnz.ToString(CultureInfo.InvariantCulture),limit.ToString(CultureInfo.InvariantCulture),journal,interruptAt.ToString(CultureInfo.InvariantCulture)})psi.ArgumentList.Add(a);
        var sw=Stopwatch.StartNew();using var pr=Process.Start(psi)!;var so=pr.StandardOutput.ReadToEndAsync();var se=pr.StandardError.ReadToEndAsync();
        bool exited=pr.WaitForExit(TimeSpan.FromSeconds(limit+grace));
        if(!exited){pr.Kill(entireProcessTree:true);pr.WaitForExit();}
        var wall=sw.Elapsed.TotalSeconds;
        var d=new Dictionary<string,object?>{["mode"]="hardkill",["nonzeros"]=nnz,["limit"]=limit,["grace"]=grace,["nativeInterrupt"]=interruptAt>=0,
            ["childExitedByItself"]=exited,["killed"]=!exited,["parentWallSeconds"]=Math.Round(wall,2),["withinHardLimit"]=wall<=limit+grace+2};
        var childLine=exited?so.Result.Split('\n').FirstOrDefault(l=>l.StartsWith("RESULT ",StringComparison.Ordinal)):null;d["child"]=childLine?[7..];
        // orphan check: no process may still hold the journal path in its command line
        d["orphans"]=Directory.GetDirectories("/proc").Count(p=>{try{return File.ReadAllText(Path.Combine(p,"cmdline")).Contains(journal,StringComparison.Ordinal);}catch{return false;}});
        if(!File.Exists(journal)){d["recovered"]=false;return Mem(d);}
        var parts=File.ReadAllText(journal).Trim().Split(' ');var x=parts.Skip(1).Select(v=>double.Parse(v,CultureInfo.InvariantCulture)).ToArray();
        var m=LotModel(nnz);
        d["recovered"]=true;d["recoveredReportedObjective"]=double.Parse(parts[0],CultureInfo.InvariantCulture);d["recoveredLength"]=x.Length;
        if(x.Length!=m.Columns){d["recoveredExactFeasible"]=false;d["recoveredDetail"]="length mismatch";return Mem(d);}
        var c=SparseVerifier.Check(m,x.Select((v,j)=>m.Integer[j]?Math.Round(v):v).ToArray(),2);
        d["recoveredExactFeasible"]=c.ExactFeasible;d["recoveredExactObjective"]=c.Objective.ToString();
        File.Delete(journal);return Mem(d);
    }

    public static Dictionary<string,object?> XCheck(string mps,string vipr)
    {
        var m=Mps.Read(mps,out var names);var x=ViprCrossCheck.Check(m,names,vipr);
        return new(){["matches"]=x.Matches,["detail"]=x.Detail,["solutionsFeasible"]=x.SolutionsExactFeasible,["best"]=x.BestSolutionValue?.ToString(),
            ["lower"]=x.ProvenLower?.ToString(),["upper"]=x.ProvenUpper?.ToString()};
    }

    public static Dictionary<string,object?> ViprRun(string file,string reference,double limit)
    {
        var m=Mps.Read(file);var name=Path.GetFileName(file).Replace(".mps.gz","").Replace(".mps","");
        var dir=Path.Combine(Work,"vipr-"+name);Directory.CreateDirectory(dir);
        // SCIP never reads the original decimal file: it reads OUR exact model written with rational tokens (see WriteMps).
        var names=Enumerable.Range(0,m.Columns).Select(j=>"C"+j.ToString(CultureInfo.InvariantCulture)).ToArray();
        var d=new Dictionary<string,object?>{["mode"]="vipr",["instance"]=name,["reference"]=reference,["columns"]=m.Columns,["rows"]=m.Rows,
            ["nonzeros"]=m.Nonzeros,["integers"]=m.Integer.Count(b=>b)};
        var cert=Path.Combine(dir,name+".vipr");foreach(var f in Directory.GetFiles(dir))File.Delete(f);
        var input=Path.Combine(dir,name+".rational.mps");File.WriteAllText(input,ExactLp.WriteMps(m,rational:true)!);
        // Certificate storage policy (phase 5): hard size cap; on Linux the certificate is streamed through a FIFO into zstd
        // so the uncompressed file never exists on disk; certificates of unfinished solves are deleted at once (they prove
        // nothing about optimality); proven certificates are kept compressed for re-verification when under the keep limit.
        var capMb=int.TryParse(Environment.GetEnvironmentVariable("WOWDI_VIPR_CAP_MB"),out var cm)?cm:1024;
        var keepMb=int.TryParse(Environment.GetEnvironmentVariable("WOWDI_VIPR_KEEP_MB"),out var km)?km:64;
        bool stream=OperatingSystem.IsLinux()&&Environment.GetEnvironmentVariable("WOWDI_VIPR_STREAM")!="0";
        d["certificateCapMB"]=capMb;d["streamed"]=stream;
        var raw=Path.Combine(dir,name+".vipr.zst");Process? zip=null;
        if(stream)
        {
            Exec("/usr/bin/mkfifo",cert,dir,10);
            zip=Process.Start(new ProcessStartInfo("/bin/bash",["-c",$"timeout {(int)(limit+180)} zstd -q -T1 -3 < '{cert}' > '{raw}' 2>/dev/null"]){UseShellExecute=false});
        }
        var scip=Exec(Path.Combine(Tools,"install/bin/scip"),
            $"-c \"set exact enable TRUE set certificate filename {cert.Replace('\\','/')} set certificate maxfilesize {capMb} set limits time {limit.ToString(CultureInfo.InvariantCulture)} set limits memory 1500 read {input.Replace('\\','/')} optimize quit\"",dir,limit+120);   // SCIP's shell treats backslashes as escapes
        if(zip is not null){if(!zip.WaitForExit(TimeSpan.FromSeconds(120)))zip.Kill(true);zip.WaitForExit();zip.Dispose();File.Delete(cert);}
        string? Grab(string key){var l=scip.Out.Split('\n').FirstOrDefault(x=>x.TrimStart().StartsWith(key,StringComparison.Ordinal));return l?[(l.IndexOf(':')+1)..].Trim();}
        d["scipStatus"]=Grab("SCIP Status");d["scipPrimal"]=Grab("Primal Bound");d["scipDual"]=Grab("Dual Bound");d["scipGap"]=Grab("Gap");
        d["scipSeconds"]=Math.Round(scip.Secs,2);d["scipRssMB"]=scip.RssKb/1024;
        var wrote=System.Text.RegularExpressions.Regex.Match(scip.Out,@"wrote approx\. ([0-9.]+) MB");
        var stored=stream?raw:cert;
        if(!File.Exists(stored)||new FileInfo(stored).Length==0){d["verdict"]="no certificate";d["scipTail"]=scip.Out[^Math.Min(400,scip.Out.Length)..];return Mem(d);}
        d["storedCertificateMB"]=Math.Round(new FileInfo(stored).Length/1048576.0,2);
        d["certificateMB"]=wrote.Success?double.Parse(wrote.Groups[1].Value,CultureInfo.InvariantCulture):d["storedCertificateMB"];
        bool optimal=d["scipStatus"] is string st&&st.Contains("optimal solution found");
        bool capped=d["certificateMB"] is double mb&&mb>=capMb*0.99;
        d["certificateCapped"]=capped;
        if(!optimal||capped)
        {
            File.Delete(stored);d["certificateDeleted"]=true;
            d["verdict"]=capped?"certificate reached the size cap (incomplete, not a proof)":"not solved to optimality within limit (certificate not checkable as optimality proof)";
            return Mem(d);
        }
        var done=Path.Combine(dir,name+"_complete.vipr");var doneZ=done+".zst";
        var viprcomp=Path.Combine(Tools,"vipr/build/viprcomp");var viprchk=Path.Combine(Tools,"vipr/build/viprchk");
        var comp=stream
            ?Exec("/bin/bash",$"-c \"mkfifo '{cert}' '{done}' && (timeout {(int)(limit*4+60)} bash -c \\\"zstd -dcq '{raw}' > '{cert}'\\\" >/dev/null 2>&1 </dev/null &) && (timeout {(int)(limit*4+60)} bash -c \\\"zstd -q -T1 -3 < '{done}' > '{doneZ}'\\\" >/dev/null 2>&1 </dev/null &) && timeout {(int)(limit*4+30)} {viprcomp} '{cert}'; rc=$?; exec 5<>'{cert}' 6<>'{done}'; exec 5>&- 6>&-; sleep 1; exit $rc\"",dir,limit*4+120)
            :Exec(viprcomp,cert,dir,limit*4+120);
        if(stream){File.Delete(cert);File.Delete(done);}
        var doneStored=stream?doneZ:done;
        d["completeSeconds"]=Math.Round(comp.Secs,2);d["completeRssMB"]=comp.RssKb/1024;
        if(!File.Exists(doneStored)||new FileInfo(doneStored).Length==0){d["verdict"]="viprcomp failed";d["completeTail"]=comp.Out[^Math.Min(300,comp.Out.Length)..];return Mem(d);}
        d["completeStoredMB"]=Math.Round(new FileInfo(doneStored).Length/1048576.0,2);
        var chk=stream
            ?Exec("/bin/bash",$"-c \"{viprchk} <(zstd -dcq '{doneZ}')\"",dir,limit*4+120)
            :Exec(viprchk,done,dir,limit*4+120);
        d["checkSeconds"]=Math.Round(chk.Secs,2);d["checkRssMB"]=chk.RssKb/1024;
        var okLine=chk.Out.Split('\n').FirstOrDefault(l=>l.StartsWith("Successfully verified",StringComparison.Ordinal));
        d["viprchk"]=okLine??"FAILED: "+chk.Out[^Math.Min(200,chk.Out.Length)..].Replace('\n',' ');
        ViprCrossCheck.Report x;
        if(stream)
        {
            using var dz=Process.Start(new ProcessStartInfo("zstd",["-dcq",doneZ]){RedirectStandardOutput=true,UseShellExecute=false})!;
            x=ViprCrossCheck.Check(m,names,dz.StandardOutput);
            if(!dz.HasExited)dz.Kill();dz.WaitForExit();   // the cross-check stops before the derivations; never wait on a full pipe
        }
        else x=ViprCrossCheck.Check(m,names,done);
        d["certificateMatchesModel"]=x.Matches;d["crossCheckDetail"]=x.Detail;d["certificateSolutions"]=x.Solutions;
        d["solutionsExactFeasibleOnOriginal"]=x.SolutionsExactFeasible;d["bestVerifiedSolution"]=x.BestSolutionValue?.ToString();
        d["provenLower"]=x.ProvenLower?.ToString();d["provenUpper"]=x.ProvenUpper?.ToString();
        File.Delete(stored);
        if(new FileInfo(doneStored).Length>keepMb*1048576L){File.Delete(doneStored);d["certificateKept"]=false;}else d["certificateKept"]=Path.GetFileName(doneStored);
        // proven optimal iff: viprchk verified, certificate problem == our model, a certificate solution is exactly feasible on OUR
        // model, and its exact objective equals the verified range (lower == upper == objective, accounting for the objective offset).
        // VIPR certifies the dual side of c.x (no constant): the lower end for minimisation, the upper end for maximisation.
        // Our objective is c.x + offset; optimality requires an exactly feasible solution of OUR model attaining that bound.
        var offset=m.ObjectiveOffset>=0?m.Pool[m.ObjectiveOffset]:Q.Zero;
        Q? dualSide=m.Maximize?x.ProvenUpper:x.ProvenLower;
        d["certifiedBound"]=dualSide is {} ds?(ds+offset).ToString():null;
        bool proven=okLine is not null&&x.Matches&&x.SolutionsExactFeasible&&x.BestSolutionValue is {} bv&&dualSide is {} db&&bv-offset==db;
        d["provenOptimal"]=proven;d["provenObjective"]=proven?x.BestSolutionValue!.Value.ToString():null;
        d["verdict"]=proven?"PROVEN OPTIMAL (VIPR checked + certificate==model + exact primal)":"not proven";
        return Mem(d);
    }

    public static Dictionary<string,object?> RepairRun(string file,string reference,double limit)
    {
        var m=Mps.Read(file);
        var d=new Dictionary<string,object?>{["mode"]="repair",["instance"]=Path.GetFileName(file),["reference"]=reference,
            ["columns"]=m.Columns,["rows"]=m.Rows,["nonzeros"]=m.Nonzeros,["integers"]=m.Integer.Count(b=>b)};
        var mip=HighsBridge.Solve(m,false,limit,2,interruptAt:limit);
        d["mipStatus"]=mip.Status;d["mipSeconds"]=Math.Round(mip.Seconds,2);d["mipObjective"]=mip.Objective;
        if(mip.X is not {} x)return Mem(d);
        var raw=SparseVerifier.Check(m,x.Select((v,j)=>m.Integer[j]?Math.Round(v):v).ToArray(),2);
        d["roundedExactFeasible"]=raw.ExactFeasible;d["roundedMaxViolation"]=raw.MaxRowViolation.ToDouble();
        var (ok,obj,detail,secs)=ExactLp.RepairMixed(Soplex,m,x,Work,limit);
        d["repairExactFeasible"]=ok;d["repairObjective"]=obj?.ToString();d["repairObjectiveDecimal"]=obj?.ToDouble();
        d["repairDetail"]=detail;d["repairSeconds"]=Math.Round(secs,2);
        if(obj is {} o&&mip.Objective is {} fo)d["repairMinusFloat"]=o.ToDouble()-fo;
        return Mem(d);
    }

    // ------------------------------------------------------------------ industrial simulation: integrated vs siloed departments
    public static Dictionary<string,object?> Plant(string scenario,double limit,int products,int seed)
    {
        var g=WowDi.Research.Decomposition.IntegratedPlant.Generate(products,12,4,3,5,seed,scenario);
        var m=g.BuildModel();
        var d=new Dictionary<string,object?>{["mode"]="plant",["scenario"]=scenario,["seed"]=seed,["products"]=products,["columns"]=m.Columns,["rows"]=m.Rows,["nonzeros"]=m.Nonzeros};
        var silo=g.Siloed();var sc=SparseVerifier.Check(m,silo,2);
        d["siloedExactFeasible"]=sc.ExactFeasible;d["siloedCost"]=sc.Objective.ToDouble();d["siloedBreakdown"]=g.Breakdown(silo);
        var mip=HighsBridge.Solve(m,false,limit,2,interruptAt:limit);
        d["mipStatus"]=mip.Status;d["mipSeconds"]=Math.Round(mip.Seconds,2);
        if(mip.X is {} x)
        {
            var xi=x.Select(v=>(long)Math.Round(v)).ToArray();var ic=SparseVerifier.Check(m,xi,2);
            d["integratedExactFeasible"]=ic.ExactFeasible;d["integratedCost"]=ic.Objective.ToDouble();d["integratedBreakdown"]=g.Breakdown(xi);
            if(ic.ExactFeasible&&sc.ExactFeasible)d["savingVsSiloed"]=Math.Round(1-ic.Objective.ToDouble()/sc.Objective.ToDouble(),4);
            var lp=HighsBridge.Solve(m,true,limit,2);
            if(lp.RowDual is {} y&&ic.ExactFeasible)
            {
                var cert=WowDi.Research.Certificates.SafeBound.Cleaned(m,y);
                d["certifiedBound"]=cert.Bound?.ToDouble();
                if(cert.Bound is {} bd)d["certifiedGap"]=Math.Round((ic.Objective-bd).ToDouble()/Math.Max(1,ic.Objective.ToDouble()),5);
            }
            d["solverDualBound"]=mip.DualBound;
        }
        return Mem(d);
    }

    /// <summary>LP bound of the plant with XMax big-M vs constraint-implied big-M (same integer feasible set).</summary>
    public static Dictionary<string,object?> BigMStudy(int products,int seed,string scenario)
    {
        var d=new Dictionary<string,object?>{["mode"]="bigm",["scenario"]=scenario,["seed"]=seed,["products"]=products};
        foreach(var implied in new[]{false,true})
        {
            var g=WowDi.Research.Decomposition.PlantV2.Generate(products,12,seed,scenario,true);g.ImpliedBigM=implied;var m=g.BuildModel();
            var lp=HighsBridge.Solve(m,true,60,2);var key=implied?"implied":"xmax";
            if(lp.RowDual is {} y){var c=WowDi.Research.Certificates.SafeBound.Cleaned(m,y);d[key+"CertifiedBound"]=c.Bound?.ToDouble();}
            d[key+"LpObjective"]=lp.Objective;
            var silo=g.Baseline("siloed");d[key+"SiloedFeasible"]=SparseVerifier.Check(m,silo,2).ExactFeasible;   // same plans stay feasible
        }
        return d;
    }

    /// <summary>Equal total budget: (A) MIP on the original model; (B) (l,S) cut rounds on the LP, then MIP on the tightened
    /// model for the remaining time. Plans are verified on the ORIGINAL model; bounds come from the safe bound on LP duals of
    /// each model (the tightened model has the same integer feasible set, guarded at runtime by checking every known plan).</summary>
    public static Dictionary<string,object?> PlantCutsRun(string scenario,double budget,int products,int seed)
    {
        var g=WowDi.Research.Decomposition.PlantV2.Generate(products,12,seed,scenario,true);var m0=g.BuildModel();
        var d=new Dictionary<string,object?>{["mode"]="plantcuts",["scenario"]=scenario,["seed"]=seed,["products"]=products,["budget"]=budget,["columns"]=m0.Columns,["rows"]=m0.Rows};
        var known=new List<long[]>{g.Baseline("siloed"),g.Baseline("mrp")};
        (double? obj,Q? bound,long[]? plan,string status) Solve(SparseModel m,double secs)
        {
            var mip=HighsBridge.Solve(m,false,secs,2,interruptAt:secs);
            long[]? plan=mip.X?.Select(v=>(long)Math.Round(v)).ToArray();double? obj=null;
            if(plan is not null){var c=SparseVerifier.Check(m0,plan,2);if(c.ExactFeasible)obj=c.Objective.ToDouble();else plan=null;}
            return (obj,null,plan,mip.Status);
        }
        Q? LpBound(SparseModel m){var lp=HighsBridge.Solve(m,true,60,2);return lp.RowDual is {} y?WowDi.Research.Certificates.SafeBound.Cleaned(m,y).Bound:null;}
        // (A) original
        var sw=Stopwatch.StartNew();var a=Solve(m0,budget);var la=LpBound(m0);d["A_seconds"]=Math.Round(sw.Elapsed.TotalSeconds,2);
        d["A_objective"]=a.obj;d["A_bound"]=la?.ToDouble();d["A_status"]=a.status;if(a.plan is not null)known.Add(a.plan);
        // (B) cut loop
        sw.Restart();int rounds=0;double lpObj=double.NaN;var trace=new List<double>();
        while(rounds<40&&sw.Elapsed.TotalSeconds<0.3*budget)
        {
            var m=g.BuildModel();var lp=HighsBridge.Solve(m,true,budget,2);if(lp.X is not {} x)break;lpObj=lp.Objective??double.NaN;trace.Add(Math.Round(lpObj,1));
            var cuts=WowDi.Research.Decomposition.PlantCuts.Separate(g,x);if(cuts.Count==0)break;g.Cuts.AddRange(cuts);rounds++;
        }
        var cutSeconds=sw.Elapsed.TotalSeconds;var mc=g.BuildModel();
        d["B_cutRounds"]=rounds;d["B_cuts"]=g.Cuts.Count;d["B_cutSeconds"]=Math.Round(cutSeconds,2);d["B_lpTrace"]=trace;
        var b=Solve(mc,Math.Max(1,budget-cutSeconds));var lb=LpBound(mc);d["B_seconds"]=Math.Round(sw.Elapsed.TotalSeconds,2);
        d["B_objective"]=b.obj;d["B_bound"]=lb?.ToDouble();d["B_status"]=b.status;if(b.plan is not null)known.Add(b.plan);
        // runtime guard: no known integer-feasible plan may violate any cut
        d["cutViolationsByKnownPlans"]=known.Sum(pl=>WowDi.Research.Decomposition.PlantCuts.Violations(g,pl));d["knownPlans"]=known.Count;
        double? best=new[]{a.obj,b.obj}.Where(v=>v is not null).Select(v=>v!.Value).DefaultIfEmpty(double.NaN).Min();
        if(double.IsNaN(best??double.NaN))best=null;
        double? Gap(double? obj,Q? bd)=>obj is {} o&&bd is {} q?(o-q.ToDouble())/Math.Abs(o):null;
        d["A_gapOwn"]=Gap(a.obj,la);d["B_gapOwn"]=Gap(b.obj,lb);
        return Mem(d);
    }

    /// <summary>Phase 8 gap re-measurement, equal wall budget per variant (cut loop + MIP + safe bound all inside it is NOT
    /// required: the bound LP is extra, as in phase 6): B = (l,S) cuts + MIP (phase-6 reference); C = B + MIP start from the
    /// verified rule plan; D = C + demand-capped setup big-M (valid by dominance). Objectives verified on the ORIGINAL model.</summary>
    public static Dictionary<string,object?> PlantGapP8(string scenario,double budget,int products,int seed)
    {
        var d=new Dictionary<string,object?>{["mode"]="plantgap8",["scenario"]=scenario,["seed"]=seed,["products"]=products,["budget"]=budget};
        foreach(var v in (Environment.GetEnvironmentVariable("WOWDI_GAP_VARIANTS")??"B,C,D").Split(','))
        {
            // phase 9: E = D + capacity-implied setup big-M
            var g=WowDi.Research.Decomposition.PlantV2.Generate(products,12,seed,scenario,true);g.DemandBigM=v is "D" or "E";g.ImpliedBigM=v=="E";var m0=WowDi.Research.Decomposition.PlantV2.Generate(products,12,seed,scenario,true).BuildModel();
            var sw=Stopwatch.StartNew();int rounds=0;
            while(rounds<40&&sw.Elapsed.TotalSeconds<0.3*budget)
            {var lp=HighsBridge.Solve(g.BuildModel(),true,budget,2);if(lp.X is not {} x)break;var cuts=WowDi.Research.Decomposition.PlantCuts.Separate(g,x);if(cuts.Count==0)break;g.Cuts.AddRange(cuts);rounds++;}
            var mc=g.BuildModel();var rule=g.Baseline("siloed");
            long[]? start=v=="B"?null:SparseVerifier.Check(mc,rule,1).ExactFeasible?rule:null;
            var left=Math.Max(1,budget-sw.Elapsed.TotalSeconds);
            var mip=HighsBridge.Solve(mc,false,left,2,interruptAt:left,start:start);
            double? obj=null;
            foreach(var cand in new[]{mip.X?.Select(x=>(long)Math.Round(x)).ToArray(),start})
                if(cand is not null&&SparseVerifier.Check(m0,cand,2) is {ExactFeasible:true} c&&(obj is null||c.Objective.ToDouble()<obj))obj=c.Objective.ToDouble();
            var secs=sw.Elapsed.TotalSeconds;
            var lpb=HighsBridge.Solve(mc,true,60,2);Q? bd=lpb.RowDual is {} y?WowDi.Research.Certificates.SafeBound.Cleaned(mc,y).Bound:null;
            d[v+"_objective"]=obj;d[v+"_bound"]=bd?.ToDouble();d[v+"_seconds"]=Math.Round(secs,2);d[v+"_cuts"]=g.Cuts.Count;
            d[v+"_gap"]=obj is {} o&&bd is {} q?(o-q.ToDouble())/Math.Abs(o):null;
        }
        return Mem(d);
    }

    /// <summary>Selection study (equal wall budget B per strategy): rule plan; HiGHS MIP on the original model; (l,S) cut rounds
    /// then MIP; portfolio = MIP for B/2 and cuts+MIP for B/2, best verified result. Every objective is exactly verified on
    /// the original model; features (size, budget, scenario) are recorded for the selector study.</summary>
    public static Dictionary<string,object?> PlantSelect(int products,double budget,string scenario,int seed)
    {
        var d=new Dictionary<string,object?>{["mode"]="plant-select",["products"]=products,["budget"]=budget,["scenario"]=scenario,["seed"]=seed};
        WowDi.Research.Decomposition.PlantV2 G(){return WowDi.Research.Decomposition.PlantV2.Generate(products,12,seed,scenario,true);}
        var g0=G();var m0=g0.BuildModel();d["columns"]=m0.Columns;d["rows"]=m0.Rows;d["nonzeros"]=m0.Nonzeros;
        double? Obj(long[]? plan){if(plan is null)return null;var c=SparseVerifier.Check(m0,plan,1);return c.ExactFeasible?c.Objective.ToDouble():null;}
        long[]? Round(double[]? x)=>x?.Select(v=>(long)Math.Round(v)).ToArray();
        var sw=Stopwatch.StartNew();d["rule"]=Obj(g0.Baseline("siloed"));d["ruleSeconds"]=Math.Round(sw.Elapsed.TotalSeconds,3);
        (double? Obj,double Secs) Mip(double b){var s2=Stopwatch.StartNew();var r=HighsBridge.Solve(G().BuildModel(),false,b,1,interruptAt:b);return (Obj(Round(r.X)),s2.Elapsed.TotalSeconds);}
        (double? Obj,double Secs) Cuts(double b)
        {
            var s2=Stopwatch.StartNew();var g=G();
            while(s2.Elapsed.TotalSeconds<0.3*b){var lp=HighsBridge.Solve(g.BuildModel(),true,b,1);if(lp.X is not {} x)break;var cuts=WowDi.Research.Decomposition.PlantCuts.Separate(g,x);if(cuts.Count==0)break;g.Cuts.AddRange(cuts);}
            var left=Math.Max(0.2,b-s2.Elapsed.TotalSeconds);var r=HighsBridge.Solve(g.BuildModel(),false,left,1,interruptAt:left);return (Obj(Round(r.X)),s2.Elapsed.TotalSeconds);
        }
        var a=Mip(budget);d["mip"]=a.Obj;d["mipSeconds"]=Math.Round(a.Secs,2);
        var c=Cuts(budget);d["cutsMip"]=c.Obj;d["cutsMipSeconds"]=Math.Round(c.Secs,2);
        var pa=Mip(budget/2);var pc=Cuts(budget/2);
        var pf=new[]{pa.Obj,pc.Obj,(double?)d["rule"]}.Where(v=>v is not null).Select(v=>v!.Value).DefaultIfEmpty(double.NaN).Min();
        d["portfolio"]=double.IsNaN(pf)?null:pf;d["portfolioSeconds"]=Math.Round(pa.Secs+pc.Secs,2);
        return d;
    }

    /// <summary>Incremental re-verification after a data change: CLST model A with a verified lot-for-lot plan; model B =
    /// A with demand changed for a fraction of products. Full exact check of B vs diff + incremental recheck (same verdict
    /// and objective required).</summary>
    public static Dictionary<string,object?> IncrementalRun(long nnz,double changeFraction)
    {
        var (P,_)=LotSizing.ForNonzeros(nnz);P=(int)Math.Max(1,nnz/9/20);
        var da=WowDi.Research.Decomposition.LotSizingData.Generate(P,20,2,42);var a=da.BuildModel();
        var db=WowDi.Research.Decomposition.LotSizingData.Generate(P,20,2,42);var r=new Random(7);int changed=0;
        for(int p=0;p<P;p++)if(r.NextDouble()<changeFraction){changed++;int t=r.Next(20);db.D[p,t]=db.D[p,t]+1+r.Next(5);}
        SparseModel b=null!;var buildB=T(()=>b=db.BuildModel());
        var lfl=WowDi.Research.Decomposition.LagrangianLotSizing.LotForLot(da,out var plan);var x=da.Assignment(plan);
        var d=new Dictionary<string,object?>{["mode"]="incremental",["nonzeros"]=a.Nonzeros,["rows"]=a.Rows,["productsChanged"]=changed,["buildBms"]=buildB};
        SparseCheck ca=null!;d["fullCheckAms"]=T(()=>ca=SparseVerifier.Check(a,x,2));d["planFeasibleOnA"]=ca.ExactFeasible;
        SparseCheck cb=null!;d["fullCheckBms"]=T(()=>cb=SparseVerifier.Check(b,x,2));
        SparseDiff.Changes ch=null!;d["diffMs"]=T(()=>ch=SparseDiff.Diff(a,b));
        SparseDiff.Changes ch2=null!;d["diffParallel2Ms"]=T(()=>ch2=SparseDiff.Diff(a,b,2));
        d["diffsAgree"]=ch.Rows.SequenceEqual(ch2.Rows)&&ch.Columns.SequenceEqual(ch2.Columns)&&ch.ObjectiveChanged==ch2.ObjectiveChanged;
        SparseDiff.Incremental inc=null!;d["incrementalMs"]=T(()=>inc=SparseDiff.Recheck(b,x,ca.ExactFeasible,ch,2));
        d["endToEndIncrementalMs"]=(double)d["diffParallel2Ms"]!+(double)d["incrementalMs"]!;d["endToEndFullMs"]=d["fullCheckBms"];
        d["changedRows"]=ch.Rows.Length;d["changedColumns"]=ch.Columns.Length;d["fullVerdict"]=cb.ExactFeasible;d["incrementalVerdict"]=inc.ExactFeasible;
        d["verdictsAgree"]=cb.ExactFeasible==inc.ExactFeasible&&cb.Objective==inc.Objective;d["violatedRowsFull"]=cb.ViolatedRows;d["violatedRowsIncremental"]=inc.ViolatedRows;
        return Mem(d);
    }

    /// <summary>Small exact test models (our own data) for cross-platform exact-tool checks: a 0-1 knapsack whose optimum is
    /// found by brute force, and a small lot-sizing MIP. Written with exact rational tokens.</summary>
    public static Dictionary<string,object?> TestModels(string dir)
    {
        Directory.CreateDirectory(dir);var d=new Dictionary<string,object?>{["mode"]="testmodels"};
        var r=new Random(20261201);int n=14;var w=Enumerable.Range(0,n).Select(_=>r.Next(3,40)).ToArray();var v=Enumerable.Range(0,n).Select(_=>r.Next(5,60)).ToArray();int cap=w.Sum()/3;
        var b=new SparseBuilder("knapsack14",true);for(int j=0;j<n;j++)b.AddColumn(0,1,true,v[j]);b.AddRow(Enumerable.Range(0,n).ToArray(),w.Select(x=>(long)x).ToArray(),null,cap);
        long best=0;for(int mask=0;mask<1<<n;mask++){long ww=0,vv=0;for(int j=0;j<n;j++)if((mask>>j&1)==1){ww+=w[j];vv+=v[j];}if(ww<=cap)best=Math.Max(best,vv);}
        File.WriteAllText(Path.Combine(dir,"knapsack14.mps"),ExactLp.WriteMps(b.Build(),rational:true)!);d["knapsack14"]=best;
        var ls=WowDi.Research.Decomposition.LotSizingData.Generate(4,5,2,3).BuildModel();
        File.WriteAllText(Path.Combine(dir,"lotsizing4x5.mps"),ExactLp.WriteMps(ls,rational:true)!);d["lotsizing4x5"]="unknown (compared across platforms)";
        return d;
    }

    /// <summary>Rolling-horizon replanning: a plan made on base data is executed for k=T/3 periods; then the disruption
    /// (affecting only periods >= k) becomes known. Compared on the disrupted model: (a) keep the old plan, (b) replan the
    /// future with the past frozen, (c) hindsight plan with the disruption known from period 0 (reference, not attainable).</summary>
    public static Dictionary<string,object?> Replan(string scenario,double limit,int products,int seed)
    {
        const int T=12;int k=T/3;
        var base0=WowDi.Research.Decomposition.PlantV2.Generate(products,T,seed,"base",false);var mb=base0.BuildModel();
        var d=new Dictionary<string,object?>{["mode"]="replan",["scenario"]=scenario,["seed"]=seed,["products"]=products,["revealedAtPeriod"]=k};
        var sw=Stopwatch.StartNew();var p0=HighsBridge.Solve(mb,false,limit,2,interruptAt:limit);d["initialPlanSeconds"]=Math.Round(sw.Elapsed.TotalSeconds,2);
        if(p0.X is not {} x0){d["verdict"]="no initial plan";return Mem(d);}
        var plan0=x0.Select(v=>(long)Math.Round(v)).ToArray();var c0=SparseVerifier.Check(mb,plan0,2);
        d["initialExactFeasible"]=c0.ExactFeasible;if(!c0.ExactFeasible){d["verdict"]="initial plan not exactly feasible";return Mem(d);}
        var shocked=WowDi.Research.Decomposition.PlantV2.Generate(products,T,seed,scenario,false);var ms=shocked.BuildModel();
        // (a) keep the old plan
        var keep=SparseVerifier.Check(ms,plan0,2);
        d["keepPlanExactFeasible"]=keep.ExactFeasible;d["keepPlanViolatedRows"]=keep.ViolatedRows;d["keepPlanViolatedColumns"]=keep.ViolatedColumns;
        if(keep.ExactFeasible)d["keepPlanProfit"]=-keep.Objective.ToDouble();
        // (b) replan with the executed past frozen
        shocked.Fixed=shocked.ColumnsBefore(k).ToDictionary(j=>j,j=>plan0[j]);var mf=shocked.BuildModel();
        sw.Restart();double? firstInc=null;var rp=HighsBridge.Solve(mf,false,limit,2,limit,(_,_)=>firstInc??=sw.Elapsed.TotalSeconds);d["replanFirstIncumbentSeconds"]=firstInc is {} fi?Math.Round(fi,2):null;d["replanSeconds"]=Math.Round(sw.Elapsed.TotalSeconds,2);d["replanStatus"]=rp.Status;
        if(rp.X is {} xr)
        {
            var plan1=xr.Select(v=>(long)Math.Round(v)).ToArray();
            var cf=SparseVerifier.Check(mf,plan1,2);var cs=SparseVerifier.Check(ms,plan1,2);   // also feasible on the unfrozen disrupted model
            d["replanExactFeasible"]=cf.ExactFeasible&&cs.ExactFeasible;d["replanProfit"]=-cf.Objective.ToDouble();
            d["pastUnchanged"]=shocked.ColumnsBefore(k).All(j=>plan1[j]==plan0[j]);d["replanBreakdown"]=shocked.Breakdown(plan1);
        }
        // (c) hindsight
        sw.Restart();var hs=HighsBridge.Solve(ms,false,limit,2,interruptAt:limit);d["hindsightSeconds"]=Math.Round(sw.Elapsed.TotalSeconds,2);d["hindsightStatus"]=hs.Status;
        if(hs.X is {} xh){var ph=xh.Select(v=>(long)Math.Round(v)).ToArray();var ch=SparseVerifier.Check(ms,ph,2);d["hindsightExactFeasible"]=ch.ExactFeasible;d["hindsightProfit"]=-ch.Objective.ToDouble();}
        // rule baseline facing the disruption (no optimisation)
        var bl=shocked.Baseline("siloed");shocked.Fixed=null;var cb=SparseVerifier.Check(ms,bl,2);d["siloedOnDisruptedExactFeasible"]=cb.ExactFeasible;d["siloedOnDisruptedProfit"]=-cb.Objective.ToDouble();
        return Mem(d);
    }

    public static Dictionary<string,object?> Plant2(string scenario,double limit,int products,int seed,bool budgets)
    {
        var g=WowDi.Research.Decomposition.PlantV2.Generate(products,12,seed,scenario,budgets);
        var m=g.BuildModel();
        var d=new Dictionary<string,object?>{["mode"]="plant2",["scenario"]=scenario,["seed"]=seed,["products"]=products,["budgets"]=g.BudProc is not null,
            ["columns"]=m.Columns,["rows"]=m.Rows,["nonzeros"]=m.Nonzeros};
        foreach(var kind in new[]{"siloed","mrp"})
        {
            var v=g.Baseline(kind);var c=SparseVerifier.Check(m,v,2);
            d[kind+"ExactFeasible"]=c.ExactFeasible;d[kind+"Objective"]=c.Objective.ToDouble();d[kind+"Breakdown"]=g.Breakdown(v);
            if(!c.ExactFeasible)d[kind+"Violation"]=$"rows {c.ViolatedRows} first {c.FirstViolatedRow}, cols {c.ViolatedColumns}";
        }
        var sw=Stopwatch.StartNew();
        var mip=HighsBridge.Solve(m,false,limit,2,interruptAt:limit);
        d["mipStatus"]=mip.Status;d["mipSeconds"]=Math.Round(sw.Elapsed.TotalSeconds,2);
        if(mip.X is {} x)
        {
            var xi=x.Select(v=>(long)Math.Round(v)).ToArray();var ic=SparseVerifier.Check(m,xi,2);
            d["integratedExactFeasible"]=ic.ExactFeasible;d["integratedObjective"]=ic.Objective.ToDouble();d["integratedBreakdown"]=g.Breakdown(xi);
            var lp=HighsBridge.Solve(m,true,limit,2);
            if(lp.RowDual is {} y&&ic.ExactFeasible)
            {
                var cert=WowDi.Research.Certificates.SafeBound.Cleaned(m,y);
                d["certifiedBound"]=cert.Bound?.ToDouble();
                if(cert.Bound is {} bd)d["certifiedGapAbs"]=(ic.Objective-bd).ToDouble();
            }
            if(budgets&&ic.ExactFeasible)
            {   // would integration WITHOUT departmental budgets have broken them? (same scenario, same data)
                var g0=WowDi.Research.Decomposition.PlantV2.Generate(products,12,seed,scenario,false);var m0=g0.BuildModel();
                var free=HighsBridge.Solve(m0,false,limit,2,interruptAt:limit);
                if(free.X is {} fx)
                {
                    var fi=fx.Select(v=>(long)Math.Round(v)).ToArray();var fc=SparseVerifier.Check(m0,fi,2);
                    d["unbudgetedExactFeasible"]=fc.ExactFeasible;d["unbudgetedObjective"]=fc.Objective.ToDouble();d["unbudgetedBreakdown"]=g0.Breakdown(fi);
                    var underBudgets=SparseVerifier.Check(m,fi,2);   // same columns: only the budget rows differ
                    d["unbudgetedRespectsBudgets"]=underBudgets.ExactFeasible;d["unbudgetedBudgetRowsViolated"]=underBudgets.ViolatedRows;
                }
            }
        }
        return Mem(d);
    }

    // ------------------------------------------------------------------ public benchmark instances
    public static Dictionary<string,object?> MpsRun(string file,string reference,double limit)
    {
        var d=new Dictionary<string,object?>{["mode"]="mps",["instance"]=Path.GetFileName(file),["reference"]=reference};
        SparseModel m=null!;
        try{d["readMs"]=T(()=>m=Mps.Read(file));}
        catch(Exception ex){d["error"]=ex.GetType().Name+":"+ex.Message;return Mem(d);}
        d["columns"]=m.Columns;d["rows"]=m.Rows;d["nonzeros"]=m.Nonzeros;d["integers"]=m.Integer.Count(b=>b);
        d["distinctValues"]=m.Pool.Length;d["nonDyadicValues"]=m.Pool.Count(q=>!IsPow2(q.D));
        var enc=SparseCodec.Encode(m);d["encodedBytes"]=enc.Bytes.Length;d["sha256"]=enc.Sha256;
        Solve(m,limit,d,null);
        if(reference!="none"&&double.TryParse(reference,NumberStyles.Float,CultureInfo.InvariantCulture,out var refv))
        {
            var got=d.GetValueOrDefault("mipVerifiedObjective") is string s?Q.Parse(s).ToDouble():(d.GetValueOrDefault("lpObjective") as double?);
            if(got is {} g)d["relativeErrorVsReference"]=Math.Abs(g-refv)/Math.Max(1,Math.Abs(refv));
            if(d.GetValueOrDefault("certifiedBound") is double cb)
                d["referenceRespectsBound"]=m.Maximize?refv<=cb*(1+1e-12)+1e-9:refv>=cb*(1-1e-12)-1e-9;
        }
        return Mem(d);
    }
    static bool IsPow2(System.Numerics.BigInteger v)=>!v.IsZero&&(v&(v-1)).IsZero;
}
