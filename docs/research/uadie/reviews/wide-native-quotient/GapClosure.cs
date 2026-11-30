using System.IO.Compression;
using System.Text.Json;
using System.Diagnostics;
internal record GapClosureEvidence(string Name,string Arm,IntegralMatrix Source,GapUpperCertificate Bound,string NativeStatus,long? Value,long[]? X,string Assurance,string? DecimalValue);
internal static class GapClosure
{
    private static readonly string[] Names=["r10_t100_c25_d_GEN1","r100_t100_c75_d_GEN1","r10_t100_c25_d_GEN11"];
    internal static void Verify(ZipArchive zip,GapClosureEvidence e){
        if(!Names.Contains(e.Name))throw new Exception("case");
        var m=GapExploratoryStudy.ReadMatrix(zip,e.Name);
        if(MatrixAdmission.Digest(m)!=MatrixAdmission.Digest(e.Source))throw new Exception("source identity");
        long upper=GapUpperVerifier.Verify(e.Source,e.Bound);
        bool has=e.NativeStatus is "Optimal" or "Feasible";
        if(has!=(e.X!=null)||has!=e.Value.HasValue)throw new Exception("witness shape");
        if(has&&(MatrixAdmission.Value(m,e.X!)!=e.Value||e.Value>upper))throw new Exception("primal bound");
        if(GapExploratoryStudy.ReplayDecimal(zip,e.Name,e.X,e.Value)!=e.DecimalValue)throw new Exception("decimal witness");
        string expected=has&&e.Value==upper?"ProvenOptimal":e.NativeStatus switch{"Optimal"=>"SolverOptimal","Feasible"=>"Feasible","Unknown"=>"Unknown","Infeasible"=>"SolverInfeasible",_=>throw new Exception("status")};
        if(expected!=e.Assurance)throw new Exception("assurance");
    }
    internal static void Run(string zipPath,string file){
        using var zip=ZipFile.OpenRead(zipPath);using var output=new FileStream(file,FileMode.CreateNew);
        foreach(string name in Names){
            var m=GapExploratoryStudy.ReadMatrix(zip,name);var dim=name.Split('_');int r=int.Parse(dim[0][1..]),t=int.Parse(dim[1][1..]);
            var bound=GapBound.Produce(m,r,t);
            foreach(string arm in new[]{"CP-SAT","HiGHS"}){
                long start=Stopwatch.GetTimestamp();
                var native=arm=="CP-SAT"?MatrixDispatcher.Original(m):MatrixReference.Highs(m);
                var e=MatrixStudy.Wrap(m,MatrixAdmission.Digest(m),arm,native);MatrixVerifier.Replay(e);
                var status=e.X!=null&&e.Value==bound.Upper?"ProvenOptimal":e.Assurance;
                var c=new GapClosureEvidence(name,arm,m,bound,e.Status,e.Value,e.X,status,GapExploratoryStudy.ReplayDecimal(zip,name,e.X,e.Value));
                Verify(zip,c);
                var bytes=JsonSerializer.SerializeToUtf8Bytes(c,CertifiedQuotient.Json);output.Write(bytes);output.WriteByte(10);output.Flush(true);
                Console.WriteLine(JsonSerializer.Serialize(new{name,arm,status=e.Status,assurance=status,value=e.Value,upper=bound.Upper,bytes=bytes.Length,ms=(Stopwatch.GetTimestamp()-start)*1000d/Stopwatch.Frequency}));
            }
        }
    }
    internal static void Replay(string zipPath,string file){
        using var zip=ZipFile.OpenRead(zipPath);int count=0,formal=0,rejected=0;
        foreach(string l in File.ReadLines(file)){
            var e=JsonSerializer.Deserialize<GapClosureEvidence>(l,CertifiedQuotient.Json)!;Verify(zip,e);count++;if(e.Assurance=="ProvenOptimal")formal++;
            void Reject(GapClosureEvidence bad){bool ok=false;try{Verify(zip,bad);}catch{ok=true;}if(!ok)throw new Exception("forgery");rejected++;}
            Reject(e with{Bound=e.Bound with{Upper=e.Bound.Upper-1}});
            Reject(e with{Bound=e.Bound with{Digest="wrong"}});
            if(e.X!=null){var x=e.X.ToArray();x[0]=2;Reject(e with{X=x});}
            Reject(e with{Assurance=e.Assurance=="ProvenOptimal"?"Feasible":"ProvenOptimal"});
        }
        Console.WriteLine(JsonSerializer.Serialize(new{count,formal,rejected,valid=true}));
    }
}
