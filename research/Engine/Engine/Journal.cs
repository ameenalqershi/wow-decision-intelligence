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
    public static void Flush()=>_w?.FlushPending();
}

public sealed record JournalEntry(long Seq,string Stage,long Claimed,JsonElement Plan);

/// <summary>Append-only JSON-lines file; each line is <c>body TAB sha256(body)</c>, written with an fsync so that a
/// torn, truncated or edited line is detected and skipped on recovery.</summary>
public sealed class JournalWriter(string path)
{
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
        var body=JsonSerializer.Serialize(new{seq=++_seq,stage,claimed,plan});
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
    public static (List<JournalEntry> Entries,int Corrupt) Read(string path)
    {
        var list=new List<JournalEntry>();int bad=0;
        if(!File.Exists(path))return (list,0);
        string text;
        try{using var fs=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);using var sr=new StreamReader(fs,Encoding.UTF8);text=sr.ReadToEnd();}
        catch(IOException){return (list,1);}
        foreach(var line in text.Split('\n'))
        {
            if(line.Length==0)continue;
            var tab=line.LastIndexOf('\t');
            if(tab<0||line[(tab+1)..]!=Sha(line[..tab])){bad++;continue;}
            try
            {
                using var doc=JsonDocument.Parse(line[..tab]);var r=doc.RootElement;
                list.Add(new(r.GetProperty("seq").GetInt64(),r.GetProperty("stage").GetString()??"",r.GetProperty("claimed").GetInt64(),r.GetProperty("plan").Clone()));
            }
            catch(Exception ex) when(ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException){bad++;}
        }
        return (list,bad);
    }
}
