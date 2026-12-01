using System.Text.Json;
internal static class GapCapacityChangeStudy
{
    internal static void Generate(string dir,int seed=4740101){
        Directory.CreateDirectory(dir);
        for(int h=0;h<24;h++){
            int family=h/6,r=family==3?4:3,t=family==0?12:family==2?32:20;
            var m=GapCertifiedTree.Model(seed+h,r,t);
            if(family==2)for(int i=0;i<r;i++)m.Rows[i]=m.Rows[i] with{U=80+i};
            if(family==3)for(int i=0;i<r;i++)m.Rows[i]=m.Rows[i] with{U=12+(h+i)%9};
            var b=GapBound.Produce(m,r,t);var x=GapPrimal.Construct(m,r,t,b,true);
            var prior=GapCertifiedTree.Solve(m,GapCombined.Produce(m,GapCapacityBound.Produce(m,b),x),8192);
            GapCertifiedTree.Verify(m,prior);
            var use=m.Rows.Take(r).Select(row=>row.Index.Select((k,j)=>row.Coeff[j]*prior.Witness[k]).Sum()).ToArray();
            int target=Enumerable.Range(0,r).OrderByDescending(i=>use[i]).First();
            if(use[target]<2)throw new Exception("invalid construction");
            var first=GapRevisionTransport.Revision(m,r,t,0,prior.Witness);
            var cut=MatrixAdmission.Snapshot(first);cut.Rows[target]=cut.Rows[target] with{U=use[target]-1};
            var deep=MatrixAdmission.Snapshot(cut);deep.Rows[target]=deep.Rows[target] with{U=use[target]-2};
            var expand=MatrixAdmission.Snapshot(m);expand.Rows[target]=expand.Rows[target] with{U=m.Rows[target].U+1};
            var history=new DpHistory(h,new[]{"3x12","3x20","3x32-wide","4x20-tight"}[family],h%6<2?"dev":"holdout",r,t,m,prior,[first,cut,deep,expand]);
            if(!GapDpQualification.TryWitness(first,prior.Witness,out _)||GapDpQualification.TryWitness(cut,prior.Witness,out _)||GapDpQualification.TryWitness(deep,prior.Witness,out _)||!GapDpQualification.TryWitness(expand,prior.Witness,out _))throw new Exception("fixture");
            File.WriteAllBytes(Path.Combine(dir,h+".json"),JsonSerializer.SerializeToUtf8Bytes(history,CertifiedQuotient.Json));
        }
    }
    internal static void Replay(string source,string root,bool regression){
        var refs=new Dictionary<int,long>{{8,594},{10,445},{4,339},{21,572}};
        var histories=new Dictionary<int,DpHistory>();var exacts=new Dictionary<(int,int),long>();
        int cases=0,proofs=0,formal=0,invalid=0,transport=0,expansion=0,dp=0,failed=0;
        foreach(string file in Directory.GetFiles(source,"*.json")){
            var h=JsonSerializer.Deserialize<DpHistory>(File.ReadAllBytes(file),CertifiedQuotient.Json)!;histories.Add(h.H,h);
            var session=new GapReplaySession(h.Old,h.Prior);
            for(int j=0;j<4;j++){
                var m=h.Models[j];var b=GapBound.Produce(m,h.R,h.T);var cap=GapCapacityBound.Produce(m,b);var x=GapPrimal.Construct(m,h.R,h.T,b,true);
                var refValue=GapCapacityDp.Oracle(m,h.R,h.T);
                var native=MatrixReference.Highs(m);
                if(native.Status!="Optimal"||native.Value==null||native.Flow==null)throw new Exception("native reference");
                long v=MatrixAdmission.Value(m,native.Flow);if(refValue.HasValue&&refValue!=v)throw new Exception("oracle mismatch");
                exacts.Add((h.H,j),v);
                if(regression&&j==1&&v!=refs[h.H])throw new Exception("reference expected "+h.H+" got "+v);
                bool oldValid=GapDpQualification.TryWitness(m,h.Prior.Witness,out _);
                var receipt=session.Produce(m,cap,x);
                if(receipt!=null){long u=session.Verify(m,receipt);if(u<v)throw new Exception("transport bound");if(!oldValid)transport++;}
                if(!oldValid)invalid++;
                if(!regression&&j==3){if(receipt!=null)throw new Exception("expansion accepted");expansion++;}
                Console.WriteLine(JsonSerializer.Serialize(new{kind="reference",h=h.H,j,oldValid,exact=v,oracle=refValue,transported=receipt!=null,upper=receipt?.Upper}));
            }
        }
        foreach(string line in File.ReadLines(Path.Combine(root,"outcomes.jsonl"))){
            using var doc=JsonDocument.Parse(line);var e=doc.RootElement;
            int h=e.GetProperty("h").GetInt32(),j=e.GetProperty("j").GetInt32();string arm=e.GetProperty("arm").GetString()!;
            var history=histories[h];var m=history.Models[j];var session=new GapReplaySession(history.Old,history.Prior);DpEvidence? previous=null;
            foreach(var entry in e.GetProperty("accepted").EnumerateArray()){
                string name=entry.GetProperty("name").GetString()!;
                var p=JsonSerializer.Deserialize<DpEvidence>(File.ReadAllBytes(Path.Combine(root,"runs",h+"-"+arm,name)),CertifiedQuotient.Json)!;
                if(!GapDpQualification.Verify(m,p,session)||p.Lower>exacts[(h,j)]||p.Upper<exacts[(h,j)])throw new Exception("evidence interval");
                if(previous!=null&&(previous.Lower>p.Lower||previous.Upper<p.Upper))throw new Exception("checkpoint regression");
                previous=p;proofs++;
            }
            if(previous==null)failed++;else{if(previous.Lower==previous.Upper)formal++;if(previous.Dp!=null)dp++;}
            if(e.GetProperty("version").GetString()=="after"&&(previous==null||e.GetProperty("done").ValueKind==JsonValueKind.Null))throw new Exception("worker survival");
            cases++;
        }
        Console.WriteLine(JsonSerializer.Serialize(new{kind="summary",cases,proofs,formal,invalid,transport,expansion,dp,failed,valid=true}));
    }
}
