using System.Diagnostics;
using System.Text.Json;
internal static class GapAnytimeCheckpoint
{
    private static void Kill(string stage){Console.WriteLine(stage);Console.Out.Flush();Process.GetCurrentProcess().Kill();throw new Exception("kill returned");}
    internal static void Worker(string dir,int seed,string stage){
        var m=GapCertifiedTree.Model(seed,3,20);var b=GapBound.Produce(m,3,20);var x=GapPrimal.Construct(m,3,20,b,true);
        var f=GapCombined.Produce(m,GapCapacityBound.Produce(m,b),x);
        var initial=GapCertifiedTree.Solve(m,f,1);GapCertifiedTree.Verify(m,initial);
        var final=Path.Combine(dir,"accepted.json");var staged=Path.Combine(dir,"candidate.tmp");
        void Write(GapTreeProof p){
            var bytes=JsonSerializer.SerializeToUtf8Bytes(new GapTreePacket(m,p),CertifiedQuotient.Json);
            using(var s=new FileStream(staged,FileMode.CreateNew)){s.Write(bytes);s.Flush(true);}
            using(var s=File.OpenRead(staged)){var packet=GapTreeEnvelope.Read(s);if(packet.Proof.Digest!=p.Digest)throw new Exception("identity");}
        }
        Write(initial);
        if(stage=="before-first")Kill(stage);
        File.Move(staged,final);
        if(stage=="after-first")Kill(stage);
        var next=GapCertifiedTree.Solve(m,f,8192);GapCertifiedTree.Verify(m,next);
        if(next.Lower<initial.Lower||next.Upper>initial.Upper)throw new Exception("regression");
        if(stage=="during-next"){
            using(var s=new FileStream(staged,FileMode.CreateNew)){s.Write(new byte[]{123,34,80});s.Flush(true);}
            Kill(stage);
        }
        Write(next);
        if(stage=="before-replace")Kill(stage);
        File.Move(staged,final,true);Kill(stage);
    }
    internal static void Audit(string root){
        Directory.CreateDirectory(root);int checks=0,recovered=0,absent=0,rejected=0;
        foreach(int seed in new[]{3840101,3840102,3840103})
        foreach(string stage in new[]{"before-first","after-first","during-next","before-replace","after-replace"}){
            var dir=Path.Combine(root,seed+"-"+stage);Directory.CreateDirectory(dir);
            var info=new ProcessStartInfo("dotnet"){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true};
            foreach(string arg in new[]{typeof(GapAnytimeCheckpoint).Assembly.Location,"gap-anytime-worker",dir,seed.ToString(),stage})info.ArgumentList.Add(arg);
            using var child=Process.Start(info)??throw new Exception("worker");
            var output=child.StandardOutput.ReadToEndAsync();var error=child.StandardError.ReadToEndAsync();
            if(!child.WaitForExit(10000)){child.Kill();child.WaitForExit();throw new Exception("worker timeout");}
            if(child.ExitCode!=137||output.GetAwaiter().GetResult().Trim()!=stage)throw new Exception("crash marker "+error.GetAwaiter().GetResult());
            var final=Path.Combine(dir,"accepted.json");var tmp=Path.Combine(dir,"candidate.tmp");
            var m=GapCertifiedTree.Model(seed,3,20);var b=GapBound.Produce(m,3,20);var x=GapPrimal.Construct(m,3,20,b,true);var f=GapCombined.Produce(m,GapCapacityBound.Produce(m,b),x);
            var expected=GapCertifiedTree.Solve(m,f,stage=="after-replace"?8192:1);
            if(stage=="before-first"){if(File.Exists(final))throw new Exception("premature result");absent++;}
            else{
                using var s=File.OpenRead(final);var packet=GapTreeEnvelope.Read(s);
                if(packet.Proof.Digest!=MatrixAdmission.Digest(m)||packet.Proof.Lower!=expected.Lower||packet.Proof.Upper!=expected.Upper||!packet.Proof.Tree.SequenceEqual(expected.Tree))throw new Exception("recover");
                recovered++;
            }
            if(stage=="during-next"){
                bool bad=false;try{using var s=File.OpenRead(tmp);GapTreeEnvelope.Read(s);}catch{bad=true;}if(!bad)throw new Exception("partial accepted");rejected++;
            }
            checks++;Console.WriteLine(JsonSerializer.Serialize(new{kind="case",seed,stage,exit=child.ExitCode,committed=File.Exists(final),lower=File.Exists(final)?(long?)expected.Lower:null,upper=File.Exists(final)?(long?)expected.Upper:null,staged=File.Exists(tmp)}));
        }
        Console.WriteLine(JsonSerializer.Serialize(new{kind="summary",checks,recovered,absent,rejected,valid=true}));
    }
}
