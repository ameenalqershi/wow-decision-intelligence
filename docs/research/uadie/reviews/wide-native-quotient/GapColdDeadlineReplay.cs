using System.Text.Json;
internal static class GapColdDeadlineReplay
{
    internal static void Run(string source,string root){
        var histories=Directory.GetFiles(source,"*.json").Select(f=>JsonSerializer.Deserialize<DpHistory>(File.ReadAllBytes(f),CertifiedQuotient.Json)!).ToDictionary(h=>h.H);
        var sessions=histories.ToDictionary(h=>h.Key,h=>new GapReplaySession(h.Value.Old,h.Value.Prior));
        var optimum=new Dictionary<(int,int),long>();
        foreach(var h in histories.Values)for(int j=0;j<4;j++)optimum.Add((h.H,j),GapCapacityDp.Oracle(h.Models[j],h.R,h.T)??throw new Exception("reference refused"));
        int records=0,proofs=0,formal=0,feasible=0,timeouts=0,formalTimeouts=0,late=0,stopped=0;
        var keys=new HashSet<string>();var tested=new HashSet<string>();
        foreach(string line in File.ReadLines(Path.Combine(root,"outcomes.jsonl"))){
            using var d=JsonDocument.Parse(line);var e=d.RootElement;
            int h=e.GetProperty("h").GetInt32(),j=e.GetProperty("j").GetInt32(),rep=e.GetProperty("rep").GetInt32();
            string arm=e.GetProperty("arm").GetString()!,mode=e.GetProperty("mode").GetString()!,version=e.GetProperty("version").GetString()!;
            string expectedDir=$"runs/{rep}-{mode}-{version}-{h}-{arm}";
            if(!keys.Add(expectedDir+"/"+j)||e.GetProperty("dir").GetString()!=expectedDir)throw new Exception("identity");
            var m=histories[h].Models[j];long exact=optimum[(h,j)];DpEvidence? prior=null;int serial=-1;double last=0;double? first=null,firstFormal=null;
            foreach(var a in e.GetProperty("accepted").EnumerateArray()){
                string name=a.GetProperty("name").GetString()!;
                var parts=Path.GetFileNameWithoutExtension(name).Split('-');
                if(parts.Length!=2||parts[0]!=j.ToString()||!int.TryParse(parts[1],out int index)||index<=serial||name!=$"{j}-{index}.json")throw new Exception("checkpoint order");
                serial=index;double arrival=a.GetProperty("ms").GetDouble(),checkedMs=a.GetProperty("checkedMs").GetDouble();
                if(arrival<0||checkedMs<arrival||checkedMs>1000||checkedMs<last)throw new Exception("deadline");
                last=checkedMs;first??=checkedMs;
                var p=JsonSerializer.Deserialize<DpEvidence>(File.ReadAllBytes(Path.Combine(root,expectedDir,name)),CertifiedQuotient.Json)!;
                if(!GapDpQualification.Verify(m,p,sessions[h])||p.Lower>exact||p.Upper<exact||p.Lower!=a.GetProperty("lower").GetInt64()||p.Upper!=a.GetProperty("upper").GetInt64())throw new Exception("proof");
                if(prior!=null&&(prior.Lower>p.Lower||prior.Upper<p.Upper))throw new Exception("checkpoint regression");
                if(p.Lower==p.Upper)firstFormal??=checkedMs;
                if(p.Tree!=null&&tested.Add("tree/"+h+"/"+j)){
                    bool ok=false;try{GapCertifiedTree.Verify(m,p.Tree,()=>true);}catch(OperationCanceledException){ok=true;}if(!ok)throw new Exception("tree cancellation");stopped++;
                }
                if(p.Branch!=null&&tested.Add("branch/"+h+"/"+j)){
                    bool ok=false;try{GapDpTree.Verify(m,p.Branch,()=>true);}catch(OperationCanceledException){ok=true;}if(!ok)throw new Exception("branch cancellation");stopped++;
                }
                prior=p;proofs++;
            }
            double? Number(string k)=>e.GetProperty(k).ValueKind==JsonValueKind.Null?null:e.GetProperty(k).GetDouble();
            if(e.GetProperty("feasible").GetBoolean()!=(prior!=null)||e.GetProperty("formal").GetBoolean()!=firstFormal.HasValue||Number("firstMs")!=first||Number("formalMs")!=firstFormal||Number("lastMs")!=(prior==null?null:last))throw new Exception("receipt summary");
            if(version=="after"&&e.GetProperty("stats").ValueKind==JsonValueKind.Object){
                var s=e.GetProperty("stats");int grant=e.GetProperty("grant").GetInt32();
                if(!s.GetProperty("negotiated").GetBoolean()||s.GetProperty("budget").GetInt32()!=grant||s.GetProperty("searchLimit").GetInt32()!=Math.Max(0,grant-180)||s.GetProperty("verifyLimit").GetInt32()!=Math.Max(0,grant-60))throw new Exception("budget binding");
            }
            if(prior!=null)feasible++;if(firstFormal.HasValue)formal++;
            if(e.GetProperty("timedOut").GetBoolean()){timeouts++;if(firstFormal.HasValue)formalTimeouts++;}
            late+=e.GetProperty("late").GetArrayLength();records++;
        }
        Console.WriteLine(JsonSerializer.Serialize(new{records,proofs,feasible,formal,timeouts,formalTimeouts,late,stopped,reference=optimum.Count,valid=true}));
    }
}
