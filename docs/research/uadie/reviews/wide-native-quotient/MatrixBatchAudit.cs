using System.Diagnostics;
using System.Text.Json;
internal static class MatrixBatchAudit
{
    internal static void Run(string file,string root){
        var source=File.ReadLines(file).Select(l=>JsonSerializer.Deserialize<MatrixEvidence>(l,CertifiedQuotient.Json)!).ToArray();
        int checks=0;
        void Pass(string name,bool ok){if(!ok)throw new Exception(name);checks++;Console.WriteLine(JsonSerializer.Serialize(new{kind="check",name,valid=true}));}
        void Reject(string name,Action action){bool ok=false;try{action();}catch{ok=true;}Pass(name,ok);}
        bool Same(MatrixEvidence[] a,MatrixEvidence[] b)=>a.Length==b.Length&&a.Zip(b).All(p=>MatrixEvidenceRepository.Bytes(p.First).AsSpan().SequenceEqual(MatrixEvidenceRepository.Bytes(p.Second)));
        for(int rep=0;rep<3;rep++)foreach(string arm in rep%2==0?new[]{"single","batch"}:new[]{"batch","single"}){
            string dir=Path.Combine(root,$"{arm}-{rep}");Directory.CreateDirectory(dir);var head=UnifiedJournal.Empty;
            long start=Stopwatch.GetTimestamp(),alloc=GC.GetAllocatedBytesForCurrentThread();
            if(arm=="single"){foreach(var e in source){var r=MatrixEvidenceRepository.Append(dir,"tenant-a",head,e);if(r.Status!="Committed")throw new Exception("append");head=r.Head;}}
            else{var r=MatrixEvidenceRepository.AppendBatch(dir,"tenant-a",head,source);if(r.Status!="Committed")throw new Exception("batch");head=r.Head;}
            long written=Stopwatch.GetTimestamp();var replay=MatrixEvidenceRepository.Read(dir,"tenant-a",head);long end=Stopwatch.GetTimestamp();
            Pass(arm+"-exact-"+rep,Same(source,replay.Records));
            Console.WriteLine(JsonSerializer.Serialize(new{kind="measure",rep,arm,records=source.Length,head,writeMs=(written-start)*1000d/Stopwatch.Frequency,fullMs=(end-start)*1000d/Stopwatch.Frequency,bytes=GC.GetAllocatedBytesForCurrentThread()-alloc}));
        }
        string test=Path.Combine(root,"boundary");Directory.CreateDirectory(test);
        var prefix=MatrixEvidenceRepository.Append(test,"tenant-a",UnifiedJournal.Empty,source[0]).Head;
        var wrong=source[1] with{Digest="wrong"};Reject("invalid-batch-preflight",()=>MatrixEvidenceRepository.AppendBatch(test,"tenant-a",prefix,[source[1],wrong]));
        Pass("invalid-batch-no-publication",MatrixEvidenceRepository.Read(test,"tenant-a",prefix).Head==prefix);
        string prior=Path.Combine(test,"00000000.json");var old=File.ReadAllBytes(prior);File.WriteAllBytes(prior,old.AsSpan(0,old.Length/2).ToArray());
        Reject("corrupt-prefix",()=>MatrixEvidenceRepository.AppendBatch(test,"tenant-a",prefix,[source[1]]));File.WriteAllBytes(prior,old);
        Pass("stale",MatrixEvidenceRepository.AppendBatch(test,"tenant-a",UnifiedJournal.Empty,[source[1]]).Status=="Conflict");
        Reject("wrong-tenant",()=>MatrixEvidenceRepository.AppendBatch(test,"tenant-b",prefix,[source[1]]));
        var r2=MatrixEvidenceRepository.AppendBatch(test,"tenant-a",prefix,source.Skip(1).Take(3).ToArray());
        Pass("nonempty-prefix",r2.Status=="Committed"&&Same(source.Take(4).ToArray(),MatrixEvidenceRepository.Read(test,"tenant-a",r2.Head).Records));
        using(var lease=new FileStream(Path.Combine(test,"writer.lock"),FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
            Pass("busy",MatrixEvidenceRepository.AppendBatch(test,"tenant-a",r2.Head,[source[4]]).Status=="Busy");
        }
        Console.WriteLine(JsonSerializer.Serialize(new{kind="summary",checks,valid=true}));
    }
}
