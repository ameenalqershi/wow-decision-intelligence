using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WowDi.Research.Engine;

/// <summary>Phase 9 evidence key ring: ECDSA P-256 signing keys with rotation. Only the ACTIVE private key exists on disk
/// (0600, in the supervisor's own directory — invisible to sandboxed workers); every key ever used keeps its PUBLIC key in
/// public/&lt;id&gt;.pem so that old evidence remains verifiable after rotation. Verification needs public keys only.</summary>
public sealed class EvidenceKeyRing
{
    public string Dir{get;}
    public static string DefaultDir=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData,Environment.SpecialFolderOption.Create),"wowdi-engine","keys");
    public string PrivatePath=>Path.Combine(Dir,"active.p8");
    public string PublicDir=>Path.Combine(Dir,"public");
    private ECDsa _key=null!;public string KeyId{get;private set;}="";

    public EvidenceKeyRing(string? dir=null)
    {
        Dir=dir??DefaultDir;Directory.CreateDirectory(PublicDir);
        if(File.Exists(PrivatePath)){_key=ECDsa.Create();_key.ImportPkcs8PrivateKey(File.ReadAllBytes(PrivatePath),out _);KeyId=Id(_key);}
        else Rotate();
    }
    static string Id(ECDsa k)=>Convert.ToHexStringLower(SHA256.HashData(k.ExportSubjectPublicKeyInfo()))[..16];

    /// <summary>New active key; the old private key is destroyed, its public key stays for verification.</summary>
    public string Rotate()
    {
        var k=ECDsa.Create(ECCurve.NamedCurves.nistP256);var id=Id(k);
        File.WriteAllText(Path.Combine(PublicDir,id+".pem"),k.ExportSubjectPublicKeyInfoPem());
        var tmp=PrivatePath+".tmp";
        using(var fs=new FileStream(tmp,FileMode.Create,FileAccess.Write,FileShare.None))fs.Write(k.ExportPkcs8PrivateKey());
        if(!OperatingSystem.IsWindows())File.SetUnixFileMode(tmp,UnixFileMode.UserRead|UnixFileMode.UserWrite);
        File.Move(tmp,PrivatePath,true);_key?.Dispose();_key=k;KeyId=id;return id;
    }
    public string Sign(byte[] data)=>Convert.ToBase64String(_key.SignData(data,HashAlgorithmName.SHA256));

    public static bool Verify(string publicDir,string keyId,byte[] data,string signatureB64)
    {
        if(keyId.Length!=16||keyId.Any(c=>!Uri.IsHexDigit(c)))return false;
        var pem=Path.Combine(publicDir,keyId+".pem");if(!File.Exists(pem))return false;
        using var k=ECDsa.Create();k.ImportFromPem(File.ReadAllText(pem));
        if(Id(k)!=keyId)return false;   // a planted public key under a wrong name is not accepted
        try{return k.VerifyData(data,Convert.FromBase64String(signatureB64),HashAlgorithmName.SHA256);}catch(FormatException){return false;}
    }
}

/// <summary>Append-only, hash-chained evidence log of a decision store (phase 9). Entry n = {seq, requestId, manifest
/// SHA-256, key id, prev = hash of entry n-1}; its hash is signed with the evidence key. An ANCHOR (last seq + hash) is
/// written outside the store after every append (and can be copied to an external system): deleting, reordering or
/// duplicating entries breaks the chain; replacing the whole log with an older copy no longer matches the anchor;
/// editing a decision changes its manifest hash; signatures bind every entry to a key.</summary>
public static class EvidenceLog
{
    public sealed record Entry(long Seq,string RequestId,string ManifestSha256,string KeyId,string Prev,string Hash,string Signature);
    public sealed record Anchor(long Seq,string Hash);
    static readonly object Gate=new();

    static string HashOf(long seq,string requestId,string manifest,string keyId,string prev)=>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"wowdi.evidence/1|{seq}|{requestId}|{manifest}|{keyId}|{prev}")));

    public static Entry Append(string store,EvidenceKeyRing keys,string anchorPath,string requestId,string manifestSha)
    {
        lock(Gate)
        {
            var path=Path.Combine(store,"evidence-log.jsonl");var last=Read(path).LastOrDefault();
            long seq=(last?.Seq??0)+1;var prev=last?.Hash??new string('0',64);
            var h=HashOf(seq,requestId,manifestSha,keys.KeyId,prev);
            var e=new Entry(seq,requestId,manifestSha,keys.KeyId,prev,h,keys.Sign(Encoding.UTF8.GetBytes(h)));
            using(var fs=new FileStream(path,FileMode.Append,FileAccess.Write,FileShare.Read)){var b=Encoding.UTF8.GetBytes(JsonSerializer.Serialize(e)+"\n");fs.Write(b);fs.Flush(true);}
            var tmp=anchorPath+".tmp";File.WriteAllText(tmp,JsonSerializer.Serialize(new Anchor(seq,h)));File.Move(tmp,anchorPath,true);
            return e;
        }
    }

    public static List<Entry> Read(string path)
    {
        if(!File.Exists(path))return [];
        return File.ReadAllLines(path).Where(l=>l.Length>0).Select(l=>{try{return JsonSerializer.Deserialize<Entry>(l);}catch(JsonException){return null;}}).Select(e=>e??new Entry(-1,"","","","","","")).ToList();
    }

    /// <summary>Every problem found (empty = intact): chain, hashes, signatures, anchor, duplicates, and for every entry the
    /// current manifest of its decision (hash) and the decision's own signature and file hashes.</summary>
    public static List<string> Verify(string store,string publicDir,Anchor? anchor)
    {
        var bad=new List<string>();var entries=Read(Path.Combine(store,"evidence-log.jsonl"));
        var prev=new string('0',64);long expect=1;var seen=new HashSet<string>(StringComparer.Ordinal);
        foreach(var e in entries)
        {
            if(e.Seq!=expect){bad.Add($"entry {expect}: sequence {e.Seq} (deleted, reordered or inserted entries)");}
            if(e.Prev!=prev)bad.Add($"entry {e.Seq}: chain broken (previous hash mismatch)");
            if(HashOf(e.Seq,e.RequestId,e.ManifestSha256,e.KeyId,e.Prev)!=e.Hash)bad.Add($"entry {e.Seq}: hash mismatch (entry edited)");
            if(!EvidenceKeyRing.Verify(publicDir,e.KeyId,Encoding.UTF8.GetBytes(e.Hash),e.Signature))bad.Add($"entry {e.Seq}: signature invalid or unknown key");
            if(!seen.Add(e.RequestId))bad.Add($"entry {e.Seq}: request {e.RequestId} logged twice");
            var dir=Path.Combine(store,e.RequestId);var sums=Path.Combine(dir,"SHA256SUMS");
            if(!File.Exists(sums))bad.Add($"entry {e.Seq}: decision {e.RequestId} missing (deleted evidence)");
            else
            {
                if(Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(sums)))!=e.ManifestSha256)bad.Add($"entry {e.Seq}: manifest of {e.RequestId} changed after logging");
                bad.AddRange(EvidenceSigner.Verify(dir,publicDir).Select(x=>$"{e.RequestId}: {x}"));
            }
            prev=e.Hash;expect=e.Seq+1;
        }
        if(anchor is not null)
        {
            var last=entries.LastOrDefault();
            if(last is null||last.Seq!=anchor.Seq||last.Hash!=anchor.Hash)bad.Add($"log does not end at the anchor (seq {anchor.Seq}): truncated or replaced by an older copy");
        }
        return bad;
    }

    public static Anchor? LoadAnchor(string path)=>File.Exists(path)?JsonSerializer.Deserialize<Anchor>(File.ReadAllText(path)):null;
}

/// <summary>Per-decision signature (phase 9: ECDSA instead of HMAC). The manifest lists every file with its SHA-256; the
/// signature binds the manifest to a key id. Verification needs public keys only.</summary>
public static class EvidenceSigner
{
    public static void Sign(string dir,EvidenceKeyRing keys)
    {
        var sums=File.ReadAllBytes(Path.Combine(dir,"SHA256SUMS"));
        File.WriteAllText(Path.Combine(dir,"SHA256SUMS.sig"),$"ecdsa-p256-sha256 key={keys.KeyId} {keys.Sign(sums)}\n");
    }

    public static List<string> Verify(string dir,string publicDir)
    {
        var bad=new List<string>();var sumsPath=Path.Combine(dir,"SHA256SUMS");var sigPath=Path.Combine(dir,"SHA256SUMS.sig");
        if(!File.Exists(sumsPath)||!File.Exists(sigPath)){bad.Add("manifest or signature missing");return bad;}
        var sums=File.ReadAllBytes(sumsPath);var parts=File.ReadAllText(sigPath).Trim().Split(' ');
        if(parts.Length!=3||parts[0]!="ecdsa-p256-sha256"||!parts[1].StartsWith("key=",StringComparison.Ordinal))bad.Add("signature format");
        else if(!EvidenceKeyRing.Verify(publicDir,parts[1][4..],sums,parts[2]))bad.Add("manifest signature invalid (manifest edited, or unknown key)");
        var listed=new HashSet<string>(StringComparer.Ordinal);
        foreach(var line in Encoding.UTF8.GetString(sums).Split('\n',StringSplitOptions.RemoveEmptyEntries))
        {
            var sp=line.IndexOf("  ",StringComparison.Ordinal);if(sp<0){bad.Add("bad manifest line");continue;}
            var rel=line[(sp+2)..];listed.Add(rel);var f=Path.Combine(dir,rel);
            if(!File.Exists(f))bad.Add("missing: "+rel);
            else if(Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(f)))!=line[..sp])bad.Add("hash mismatch: "+rel);
        }
        foreach(var f in Directory.GetFiles(dir,"*",SearchOption.AllDirectories))
        {var rel=Path.GetRelativePath(dir,f).Replace('\\','/');if(rel is not ("SHA256SUMS" or "SHA256SUMS.sig")&&!listed.Contains(rel))bad.Add("unlisted file: "+rel);}
        return bad;
    }
}
