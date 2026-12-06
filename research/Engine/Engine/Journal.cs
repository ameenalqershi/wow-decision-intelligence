using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WowDi.Research.Engine;

/// <summary>Progressive incumbent journal (worker side). Handlers offer every candidate as soon as it exists; only strictly
/// improving claims are written, at most one write per <see cref="MinInterval"/> (the newest pending one is flushed by the
/// worker's heartbeat). Claims are NOT trusted: the supervisor re-verifies every journaled plan exactly.
/// Outside a worker process no journal is attached and <see cref="Offer"/> is a no-op.</summary>
public static class Incumbent
{
    private static JournalWriter? _w;
    public static bool Active=>_w is not null;
    public static void Attach(JournalWriter? w)=>_w=w;
    public static void Offer(string stage,long claimed,JsonElement plan)=>_w?.Offer(stage,claimed,plan);
    /// <summary>A lower bound (minimisation) with the certificate the supervisor needs to re-check it independently.</summary>
    public static void OfferBound(string method,long value,JsonElement? certificate)=>_w?.OfferBound(method,value,certificate);
    public static void Flush()=>_w?.FlushPending();
}

/// <summary>Kind "plan": Claimed = claimed objective, Plan = candidate. Kind "bound": Claimed = bound value, Stage = method,
/// Plan = certificate (or null). Fingerprint = model/data fingerprint of the request the entry belongs to.</summary>
public sealed record JournalEntry(long Seq,string Stage,long Claimed,JsonElement Plan,string Kind="plan",string Fingerprint="");
public sealed record JournalRead(List<JournalEntry> Entries,int Corrupt,bool TornTail);

/// <summary>Model/data fingerprint: SHA-256 of family, canonical data and manifest. A journaled plan or bound is only
/// reused for exactly the same model (same data, same provenance); any change invalidates it.</summary>
public static class Fingerprint
{
    public static string Of(DecisionRequest r)=>Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(
        "wowdi.model/1\n"+r.Family+"\n"+JsonSerializer.Serialize(r.Data)+"\n"+(r.Manifest is null?"":JsonSerializer.Serialize(r.Manifest,Json.Options)))));
}

/// <summary>Append-only JSON-lines file; each line is <c>body TAB sha256(body)</c>, written with an fsync so that a
/// torn, truncated or edited line is detected and skipped on recovery.</summary>
public sealed class JournalWriter(string path,string fingerprint="")
{
    private long _bestBound=long.MinValue;
    public void OfferBound(string method,long value,JsonElement? cert)
    {
        lock(_gate)
        {
            if(value<=_bestBound)return;_bestBound=value;
            var body=JsonSerializer.Serialize(new{seq=++_seq,kind="bound",stage=method,claimed=value,plan=cert,fingerprint});
            WriteRaw(path,body+"\t"+Sha(body)+"\n");Written++;
        }
    }
    public static readonly TimeSpan MinInterval=TimeSpan.FromMilliseconds(100);
    private readonly object _gate=new();private long _seq;private long _best=long.MaxValue;
    private DateTime _last=DateTime.MinValue;private (string Stage,long Claimed,JsonElement Plan)? _pending;
    public int Written{get;private set;}
    public string FilePath=>path;
    /// <summary>Test hook (fault injection): called after every write with the number of lines written so far.</summary>
    public Action<int>? AfterWrite{get;set;}

    public void Offer(string stage,long claimed,JsonElement plan)
    {
        int n;
        lock(_gate)
        {
            if(claimed>=_best)return;
            _best=claimed;
            if(DateTime.UtcNow-_last<MinInterval){_pending=(stage,claimed,plan.Clone());return;}
            _pending=null;n=Write(stage,claimed,plan);
        }
        AfterWrite?.Invoke(n);   // outside the lock: a test hook that blocks must not stall the heartbeat's flush
    }

    public void FlushPending()
    {
        int n;
        lock(_gate){if(_pending is not {} p)return;_pending=null;n=Write(p.Stage,p.Claimed,p.Plan);}
        AfterWrite?.Invoke(n);
    }

    private int Write(string stage,long claimed,JsonElement plan)
    {
        var body=JsonSerializer.Serialize(new{seq=++_seq,kind="plan",stage,claimed,plan,fingerprint});
        WriteRaw(path,body+"\t"+Sha(body)+"\n");
        _last=DateTime.UtcNow;return ++Written;
    }

    public static void WriteRaw(string path,string line)
    {
        using var fs=new FileStream(path,FileMode.Append,FileAccess.Write,FileShare.Read);
        var b=Encoding.UTF8.GetBytes(line);fs.Write(b);fs.Flush(true);
    }

    public static string Sha(string body)=>Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(body)));

    /// <summary>Reads every intact line; lines with a wrong digest, bad JSON or missing fields are counted as corrupt.</summary>
    public static (List<JournalEntry> Entries,int Corrupt) Read(string path){var r=ReadDetailed(path);return (r.Entries,r.Corrupt);}

    /// <summary>Durable entries only. A last line without its terminating newline was not completely written before the
    /// process died (TornTail, not counted as corrupt); any other damaged line is corrupt.</summary>
    public static JournalRead ReadDetailed(string path)
    {
        var list=new List<JournalEntry>();int bad=0;bool torn=false;
        if(!File.Exists(path))return new(list,0,false);
        string text;
        try{using var fs=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);using var sr=new StreamReader(fs,Encoding.UTF8);text=sr.ReadToEnd();}
        catch(IOException){return new(list,1,false);}
        var lines=text.Split('\n');
        if(lines.Length>0&&lines[^1].Length>0){torn=true;lines=lines[..^1];}   // incomplete final write
        foreach(var line in lines)
        {
            if(line.Length==0)continue;
            var tab=line.LastIndexOf('\t');
            if(tab<0||line[(tab+1)..]!=Sha(line[..tab])){bad++;continue;}
            try
            {
                using var doc=JsonDocument.Parse(line[..tab]);var r=doc.RootElement;
                list.Add(new(r.GetProperty("seq").GetInt64(),r.GetProperty("stage").GetString()??"",r.GetProperty("claimed").GetInt64(),r.GetProperty("plan").Clone(),
                    r.TryGetProperty("kind",out var k)?k.GetString()??"plan":"plan",r.TryGetProperty("fingerprint",out var fp)?fp.GetString()??"":""));
            }
            catch(Exception ex) when(ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException){bad++;}
        }
        return new(list,bad,torn);
    }
}
