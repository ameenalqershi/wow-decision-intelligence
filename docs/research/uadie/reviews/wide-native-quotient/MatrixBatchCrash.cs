using System.Diagnostics;
using System.Text.Json;
internal static class MatrixBatchCrash
{
    private static MatrixEvidence[] ReadSource(string file)=>File.ReadLines(file).Take(6).Select(l=>JsonSerializer.Deserialize<MatrixEvidence>(l,CertifiedQuotient.Json)!).ToArray();
    internal static void Child(string file,string dir,string stage){
        var source=ReadSource(file);var head=MatrixEvidenceRepository.Read(dir,"tenant-a",UnifiedJournal.Empty).Head;
        var r=MatrixEvidenceRepository.AppendBatch(dir,"tenant-a",head,source.Skip(1).ToArray(),1,stage);
        throw new Exception("expected child interruption, got "+r.Status);
    }
    internal static void Run(string file,string root){
        var source=ReadSource(file);int checks=0;
        void Pass(string name,bool ok){if(!ok)throw new Exception(name);checks++;Console.WriteLine(JsonSerializer.Serialize(new{kind="check",name,valid=true}));}
        bool Same(MatrixEvidence[] a,IEnumerable<MatrixEvidence> b)=>a.Length==b.Count()&&a.Zip(b).All(p=>MatrixEvidenceRepository.Bytes(p.First).AsSpan().SequenceEqual(MatrixEvidenceRepository.Bytes(p.Second)));
        foreach(string stage in new[]{"before-object","object-partial","object-synced","before-revision","revision-partial","revision-synced"}){
            string dir=Path.Combine(root,stage);Directory.CreateDirectory(dir);
            var start=MatrixEvidenceRepository.Append(dir,"tenant-a",UnifiedJournal.Empty,source[0]).Head;
            var info=new ProcessStartInfo("dotnet"){UseShellExecute=false};
            foreach(string a in new[]{typeof(MatrixBatchCrash).Assembly.Location,"matrix-batch-crash-child",file,dir,stage})info.ArgumentList.Add(a);
            using var proc=Process.Start(info)??throw new Exception("child");
            if(!proc.WaitForExit(15000)){proc.Kill();proc.WaitForExit();throw new Exception("child timeout");}
            Pass(stage+"-exit",proc.ExitCode==137);
            var replay=MatrixEvidenceRepository.Read(dir,"tenant-a",start);
            int expected=stage=="revision-synced"?3:2;
            Pass(stage+"-visible-prefix",replay.Records.Length==expected&&Same(replay.Records,source.Take(expected)));
            Pass(stage+"-stale-receipt",MatrixEvidenceRepository.AppendBatch(dir,"tenant-a",start,source.Skip(1).ToArray()).Status=="Conflict");
            var next=MatrixEvidenceRepository.AppendBatch(dir,"tenant-a",replay.Head,source.Skip(expected).ToArray());
            Pass(stage+"-recovered",next.Status=="Committed"&&Same(MatrixEvidenceRepository.Read(dir,"tenant-a",next.Head).Records,source));
        }
        Console.WriteLine(JsonSerializer.Serialize(new{kind="summary",stages=6,checks,valid=true}));
    }
}
