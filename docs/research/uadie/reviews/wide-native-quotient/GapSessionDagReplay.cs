using System.Text.Json;
internal static class GapSessionDagReplay
{
    internal static void Run(string session,string audit,string study){
        var sessions=new Dictionary<int,GapReplaySession>();var keys=new HashSet<(int,int)>();int receipts=0,formal=0,dag=0,tree=0,dagFormal=0,treeFormal=0;
        T Read<T>(JsonElement e,string key)=>e.GetProperty(key).Deserialize<T>(CertifiedQuotient.Json)!;
        foreach(string line in File.ReadLines(session)){
            using var doc=JsonDocument.Parse(line);var e=doc.RootElement;string kind=e.GetProperty("kind").GetString()!;
            if(kind=="summary")continue;
            int h=e.GetProperty("h").GetInt32();
            if(kind=="history"){
                var s=new GapReplaySession(Read<IntegralMatrix>(e,"old"),Read<GapTreeProof>(e,"prior"));
                if(s.Id!=e.GetProperty("id").GetString())throw new Exception("session id");sessions.Add(h,s);
            }else if(kind=="case"){
                if(!keys.Add((h,e.GetProperty("j").GetInt32())))throw new Exception("duplicate revision");
                var m=Read<IntegralMatrix>(e,"m");var p=Read<GapRevisionReceipt>(e,"p");var f=Read<GapRevisionProof>(e,"full");
                if(sessions[h].Verify(m,p)!=GapRevisionTransport.Verify(m,f)||p.Lower!=f.Lower||p.Delta!=f.Delta)throw new Exception("replay mismatch");
                receipts++;if(p.Lower==p.Upper)formal++;
            }else throw new Exception("record kind");
        }
        foreach(string line in File.ReadLines(audit)){
            using var doc=JsonDocument.Parse(line);var e=doc.RootElement;if(e.GetProperty("kind").GetString()=="summary")continue;
            var m=Read<IntegralMatrix>(e,"m");long exact=e.GetProperty("exact").GetInt64();
            foreach(string key in new[]{"p","small"}){
                var p=Read<GapDagProof>(e,key);GapResidualDag.Verify(m,p);
                if(p.Lower>exact||p.Upper<exact||key=="p"&&p.Lower!=p.Upper)throw new Exception("audit interval");
                dag++;if(p.Lower==p.Upper)dagFormal++;
            }
        }
        foreach(string line in File.ReadLines(study)){
            using var doc=JsonDocument.Parse(line);var e=doc.RootElement;var m=Read<IntegralMatrix>(e,"m");
            if(e.GetProperty("arm").GetString()=="dag"){
                var p=Read<GapDagProof>(e,"proof");GapResidualDag.Verify(m,p);
                if(p.Lower!=e.GetProperty("l").GetInt64()||p.Upper!=e.GetProperty("u").GetInt64())throw new Exception("study interval");dag++;if(p.Lower==p.Upper)dagFormal++;
            }else{
                var p=Read<GapTreeProof>(e,"proof");GapCertifiedTree.Verify(m,p);
                if(p.Lower!=e.GetProperty("l").GetInt64()||p.Upper!=e.GetProperty("u").GetInt64())throw new Exception("study interval");tree++;if(p.Lower==p.Upper)treeFormal++;
            }
        }
        if(sessions.Count!=36||receipts!=288||dag!=240||tree!=48)throw new Exception("coverage");
        Console.WriteLine(JsonSerializer.Serialize(new{sessions=sessions.Count,receipts,formal,dag,dagFormal,tree,treeFormal,valid=true}));
    }
}
