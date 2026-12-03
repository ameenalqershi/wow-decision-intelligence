using System.Text.Json;
using WowDi.Research.Engine;
using Xunit;

namespace WowDi.Research.Engine.Tests;

/// <summary>Phase 9 evidence protection: ECDSA-signed decisions, a signed hash-chained log and an external anchor. Each
/// attack below must be detected; the limits (an attacker holding the active private key AND the anchor) are documented in
/// SECURITY-REVIEW.md, not tested away.</summary>
[Collection("isolation")]
public sealed class EvidenceTests:IDisposable
{
    private readonly string _root=Path.Combine(Path.GetTempPath(),"wowdi-ev-"+Guid.NewGuid().ToString("N")[..8]);
    private static WorkerLauncher Launcher=>WorkerLauncher.ForDll(Path.Combine(AppContext.BaseDirectory,"wowdi-engine.dll"));
    public void Dispose(){try{Directory.Delete(_root,true);}catch(IOException){}}

    private (Supervisor S,string Store,string Pub) Make(int decisions)
    {
        var store=Path.Combine(_root,"store");var keys=Path.Combine(_root,"keys");
        var s=new Supervisor(store,Launcher,new IsolationLimits(GraceSeconds:2,HeartbeatTimeoutSeconds:4,EvidenceKeyDir:keys));
        for(int i=0;i<decisions;i++)s.Decide(Samples.Bytes(Samples.Make("flowshop","d"+i,i+1,budget:1)));
        return (s,s.Store,Path.Combine(keys,"public"));
    }
    private static List<string> V(Supervisor s,string store,string pub)=>EvidenceLog.Verify(store,pub,EvidenceLog.LoadAnchor(s.AnchorPath));
    private static string Log(string store)=>Path.Combine(store,"evidence-log.jsonl");

    [Fact]
    public void Intact_store_verifies_and_each_attack_is_detected()
    {
        var (s,store,pub)=Make(3);using var _s=s;
        Assert.Empty(V(s,store,pub));
        var lines=File.ReadAllLines(Log(store));
        // 1. edited decision (result changed, manifest recomputed by the attacker)
        var res=Path.Combine(store,"d1","result.json");var orig=File.ReadAllText(res);File.WriteAllText(res,orig+" ");
        Assert.Contains(V(s,store,pub),w=>w.Contains("hash mismatch: result.json",StringComparison.Ordinal));File.WriteAllText(res,orig);
        // 2. deleted log entry
        File.WriteAllLines(Log(store),[lines[0],lines[2]]);Assert.Contains(V(s,store,pub),w=>w.Contains("chain broken",StringComparison.Ordinal)||w.Contains("sequence",StringComparison.Ordinal));
        // 3. duplicated entry
        File.WriteAllLines(Log(store),[..lines,lines[2]]);Assert.Contains(V(s,store,pub),w=>w.Contains("sequence",StringComparison.Ordinal)||w.Contains("logged twice",StringComparison.Ordinal));
        // 4. truncation (the newest decision's entry removed) -> anchor mismatch
        File.WriteAllLines(Log(store),lines[..2]);Assert.Contains(V(s,store,pub),w=>w.Contains("anchor",StringComparison.Ordinal));
        File.WriteAllLines(Log(store),lines);Assert.Empty(V(s,store,pub));
        // 5. deleted evidence
        var d2=Path.Combine(store,"d2");var bak=d2+".bak";Directory.Move(d2,bak);
        Assert.Contains(V(s,store,pub),w=>w.Contains("missing (deleted evidence)",StringComparison.Ordinal));Directory.Move(bak,d2);
        // 6. swapped model/data: request of d0 replaced by d1's
        var r0=Path.Combine(store,"d0","request.json");var o0=File.ReadAllBytes(r0);File.Copy(Path.Combine(store,"d1","request.json"),r0,true);
        Assert.NotEmpty(V(s,store,pub));File.WriteAllBytes(r0,o0);
        // 7. forged entry signed with an attacker's own key (and his public key planted under a fake id)
        var e=JsonSerializer.Deserialize<EvidenceLog.Entry>(lines[2])!;
        using var atk=System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        File.WriteAllText(Path.Combine(pub,"0123456789abcdef.pem"),atk.ExportSubjectPublicKeyInfoPem());
        var forged=e with{KeyId="0123456789abcdef",Signature=Convert.ToBase64String(atk.SignData(System.Text.Encoding.UTF8.GetBytes(e.Hash),System.Security.Cryptography.HashAlgorithmName.SHA256))};
        File.WriteAllLines(Log(store),[lines[0],lines[1],JsonSerializer.Serialize(forged)]);
        Assert.Contains(V(s,store,pub),w=>w.Contains("signature invalid or unknown key",StringComparison.Ordinal));
        File.WriteAllLines(Log(store),lines);File.Delete(Path.Combine(pub,"0123456789abcdef.pem"));
        Assert.Empty(V(s,store,pub));
    }

    [Fact]
    public void Rollback_to_an_older_copy_of_the_store_is_detected_by_the_anchor()
    {
        var (s,store,pub)=Make(2);using var _s=s;
        var copy=Path.Combine(_root,"old-copy");CopyDir(store,copy);
        s.Decide(Samples.Bytes(Samples.Make("flowshop","d9",9,budget:1)));
        Assert.Empty(V(s,store,pub));
        Directory.Delete(store,true);CopyDir(copy,store);   // the attacker restores yesterday's store (self-consistent)
        Assert.Contains(V(s,store,pub),w=>w.Contains("anchor",StringComparison.Ordinal));
        Assert.Empty(EvidenceLog.Verify(store,pub,null));     // without the anchor the old copy looks valid: why the anchor matters
    }

    [Fact]
    public void Key_rotation_keeps_old_evidence_verifiable_and_destroys_the_old_private_key()
    {
        var (s,store,pub)=Make(1);using var _s=s;
        var oldId=s.Keys.KeyId;var oldPriv=File.ReadAllBytes(s.Keys.PrivatePath);
        var newId=s.Keys.Rotate();Assert.NotEqual(oldId,newId);
        Assert.False(File.ReadAllBytes(s.Keys.PrivatePath).AsSpan().SequenceEqual(oldPriv));
        s.Decide(Samples.Bytes(Samples.Make("flowshop","after",4,budget:1)));
        Assert.Empty(V(s,store,pub));
        var keyIds=EvidenceLog.Read(Log(store)).Select(e=>e.KeyId).Distinct().ToList();
        Assert.Equal([oldId,newId],keyIds);
    }

    private static void CopyDir(string from,string to)
    {
        foreach(var d in Directory.GetDirectories(from,"*",SearchOption.AllDirectories))Directory.CreateDirectory(d.Replace(from,to));
        Directory.CreateDirectory(to);
        foreach(var f in Directory.GetFiles(from,"*",SearchOption.AllDirectories))File.Copy(f,f.Replace(from,to),true);
    }
}
