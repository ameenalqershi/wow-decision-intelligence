using System.Diagnostics;
using System.Text.Json;
internal static class LaminarIntegrationStudy
{
    internal static IntegralMatrix Model(string f,int seed,int rev){
        if(f is "nested" or "deep" or "forest" or "infeasible")return LaminarDirectStudy.Model(f,seed,rev);
        if(f is "crossing" or "duplicate")return LaminarStudy.Model(seed,128,f,rev);
        return MatrixStudy.Model(f,seed,rev);
    }
    internal static void Run(){
        foreach(string family in new[]{"nested","deep","forest","infeasible","crossing","duplicate","blocks","quotas","assignment","sparse","mixed","overlap","weighted","flow"})
        for(int h=0;h<12;h++){
            int seed=3480101+h;
            var sessions=new[]{new MatrixDispatcher(preserveNetworkRows:true),new MatrixDispatcher(preserveNetworkRows:true,laminar:true)};
            for(int rev=0;rev<2;rev++){
                var m=Model(family,seed,rev);var results=new List<MatrixEvidence>();
                for(int a=0;a<2;a++){
                    int i=(h+rev+a)%2;long start=Stopwatch.GetTimestamp(),alloc=GC.GetAllocatedBytesForCurrentThread();
                    var trace=new PhaseTrace();var e=sessions[i].Decide(m,trace);MatrixVerifier.Replay(e);var bytes=JsonSerializer.SerializeToUtf8Bytes(e,CertifiedQuotient.Json);
                    long ticks=Stopwatch.GetTimestamp()-start;results.Add(e);
                    Console.WriteLine(JsonSerializer.Serialize(new{family,seed,rev,arm=i==1?"integrated":"G24",digest=e.Digest,status=e.Status,value=e.Value,formal=e.Assurance.StartsWith("Proven"),route=e.Route,ticks,frequency=Stopwatch.Frequency,bytes=GC.GetAllocatedBytesForCurrentThread()-alloc,evidenceBytes=bytes.Length,phases=trace.Ticks}));
                }
                var x=results[0];var y=results[1];
                if(x.Status=="Optimal"&&y.Status=="Optimal"&&x.Value!=y.Value||x.Status=="Infeasible"&&y.X!=null||y.Status=="Infeasible"&&x.X!=null)throw new Exception("differential");
                if(x.Route!="laminar"&&y.Route!="laminar"&&!JsonSerializer.SerializeToUtf8Bytes(x,CertifiedQuotient.Json).AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(y,CertifiedQuotient.Json)))throw new Exception("fallback changed");
            }
        }
    }
    internal static void Audit(string root,string oldEvidence){
        int checks=0;
        void Pass(string name,bool valid){if(!valid)throw new Exception(name);checks++;Console.WriteLine(JsonSerializer.Serialize(new{kind="check",name,valid=true}));}
        void Reject(string name,MatrixEvidence e){bool ok=false;try{MatrixVerifier.Replay(e);}catch{ok=true;}Pass(name,ok);}
        var old=File.ReadLines(oldEvidence).Select(l=>JsonSerializer.Deserialize<MatrixEvidence>(l,CertifiedQuotient.Json)!).ToArray();
        int legacy=0;foreach(var line in File.ReadLines(oldEvidence)){
            var e=JsonSerializer.Deserialize<MatrixEvidence>(line,CertifiedQuotient.Json)!;MatrixVerifier.Replay(e);
            if(JsonSerializer.Serialize(e,CertifiedQuotient.Json)!=line)throw new Exception("legacy bytes");legacy++;
        }
        Pass("legacy-byte-compatibility",legacy==72);
        var list=new List<MatrixEvidence>();
        foreach(string family in new[]{"nested","deep","forest","infeasible","crossing","duplicate"}){
            var m=Model(family,3510101,0);var e=new MatrixDispatcher(preserveNetworkRows:true,laminar:true).Decide(m,new());MatrixVerifier.Replay(e);
            bool admitted=family is "nested" or "deep" or "forest" or "infeasible";
            Pass(family+"-route",admitted==(e.Laminar!=null));list.Add(e);
            if(admitted){
                var p=e.Laminar!;var o=p.Owner.ToArray();o[0]=m.Rows.Length;
                Reject(family+"-owner",e with{Laminar=p with{Owner=o}});
                Reject(family+"-digest",e with{Laminar=p with{Digest="wrong"}});
                Reject(family+"-mixed-proof",e with{Network=new MatrixNetworkProof(e.Digest,[],[])});
                Reject(family+"-assurance",e with{Assurance="Unknown"});
            }
        }
        Directory.CreateDirectory(root);
        var input=old.Take(6).Concat(list).ToArray();
        var a=MatrixEvidenceRepository.AppendBatch(root,"tenant-a",UnifiedJournal.Empty,input);
        var b=MatrixEvidenceRepository.Read(root,"tenant-a",a.Head);
        Pass("mixed-store-replay",a.Status=="Committed"&&b.Records.Length==input.Length&&input.Zip(b.Records).All(p=>MatrixEvidenceRepository.Bytes(p.First).AsSpan().SequenceEqual(MatrixEvidenceRepository.Bytes(p.Second))));
        Console.WriteLine(JsonSerializer.Serialize(new{kind="summary",checks,legacy,records=input.Length,valid=true}));
    }
}
