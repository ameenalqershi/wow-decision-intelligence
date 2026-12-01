using System.Text.Json;
internal static class GapDpDirected
{
    internal static void Run(){
        int cases=0,below=0,closures=0,formal=0,partial=0,rootRejected=0;
        for(int h=0;h<96;h++){
            int t=h<48?12:20;var m=GapCertifiedTree.Model(4710101+h,3,t);
            var b=GapBound.Produce(m,3,t);var cap=GapCapacityBound.Produce(m,b);
            var x=GapPrimal.Construct(m,3,t,b,true);var f=GapCombined.Produce(m,cap,x);
            var exact=GapCapacityDp.Oracle(m,3,t)??throw new Exception("reference gate");
            var q=GapDpTree.Solve(m,f,1024);GapDpTree.Verify(m,q);
            var p=q.Tree;
            if(p.Lower>exact||p.Upper<exact)throw new Exception("interval");
            if(p.Tree[0]==1&&q.Closures>0)below++;
            if(GapCapacityDp.Estimate(m,3,t,100_000)==null)rootRejected++;
            closures+=q.Closures;if(p.Lower==p.Upper)formal++;else partial++;
            cases++;Console.WriteLine(JsonSerializer.Serialize(new{kind="case",h,t,m,q,exact},CertifiedQuotient.Json));
        }
        if(below==0)throw new Exception("no below-root closures");
        Console.WriteLine(JsonSerializer.Serialize(new{kind="summary",cases,below,closures,formal,partial,rootRejected,valid=true}));
    }
    internal static void DeadlineWorker(string source,string dir,string stage){
        var h=JsonSerializer.Deserialize<DpHistory>(File.ReadAllBytes(source),CertifiedQuotient.Json)!;
        var m=h.Models[0];int r=h.R,t=h.T;var b=GapBound.Produce(m,r,t);var cap=GapCapacityBound.Produce(m,b);var x=GapPrimal.Construct(m,r,t,b,true);
        var initial=new DpEvidence(cap.Digest,"initial",x,MatrixAdmission.Value(m,x),cap.Upper,cap);
        void Save(DpEvidence e,string name,bool signal){
            if(!GapDpQualification.Verify(m,e,null))throw new Exception("verify");
            string tmp=Path.Combine(dir,name+".tmp");
            using(var f=new FileStream(tmp,FileMode.CreateNew)){f.Write(JsonSerializer.SerializeToUtf8Bytes(e,CertifiedQuotient.Json));f.Flush(true);}
            File.Move(tmp,Path.Combine(dir,name));
            if(signal){Console.WriteLine("saved "+name);Console.Out.Flush();}
        }
        if(stage=="before-first")Thread.Sleep(5000);
        Save(initial,"initial.json",true);
        if(stage=="after-first")Thread.Sleep(5000);
        var dp=GapCapacityDp.Solve(m,r,t)??throw new Exception("dp");
        Save(new(cap.Digest,"dp",dp.Witness,dp.Value,dp.Value,cap,Dp:dp),"final.json",false);
        // An independently checked and saved result is not accepted without a timely receipt.
        Thread.Sleep(5000);Console.WriteLine("saved final.json");
    }
    internal static void DeadlineReplay(string root,string source){
        var h=JsonSerializer.Deserialize<DpHistory>(File.ReadAllBytes(source),CertifiedQuotient.Json)!;int count=0;
        foreach(string stage in new[]{"before-first","after-first","before-receipt"}){
            string file=Path.Combine(root,stage,"initial.json");
            if(stage=="before-first"){if(File.Exists(file))throw new Exception("premature save");continue;}
            var p=JsonSerializer.Deserialize<DpEvidence>(File.ReadAllBytes(file),CertifiedQuotient.Json)!;
            if(!GapDpQualification.Verify(h.Models[0],p,null))throw new Exception("replay");count++;
            if(stage=="before-receipt"&&!File.Exists(Path.Combine(root,stage,"final.json")))throw new Exception("expected unreceived file");
        }
        Console.WriteLine(JsonSerializer.Serialize(new{replayed=count,valid=true}));
    }
}
