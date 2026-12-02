using System.Text.Json;
using WowDi.Research.Engine;
using Xunit;

namespace WowDi.Research.Engine.Tests;

/// <summary>The incumbent journal: only strictly improving claims are written, writes are rate-limited with the newest
/// pending entry flushed later, and every damaged line (torn, edited, malformed) is skipped on recovery.</summary>
public sealed class JournalTests:IDisposable
{
    private readonly string _path=Path.Combine(Path.GetTempPath(),"wowdi-journal-"+Guid.NewGuid().ToString("N")[..8]+".jsonl");
    public void Dispose(){if(File.Exists(_path))File.Delete(_path);}
    private static JsonElement P(int v)=>JsonSerializer.SerializeToElement(new{sequence=new[]{v}});

    [Fact]
    public void Only_strict_improvements_are_journaled_and_pending_ones_are_flushed()
    {
        var w=new JournalWriter(_path);
        w.Offer("a",100,P(1));                 // written
        w.Offer("b",100,P(2));                 // not an improvement: ignored
        w.Offer("c",120,P(3));                 // worse: ignored
        w.Offer("d",90,P(4));                  // improvement within the rate limit: pending
        Assert.Equal(1,w.Written);
        w.FlushPending();Assert.Equal(2,w.Written);
        w.FlushPending();Assert.Equal(2,w.Written);   // nothing pending any more
        Thread.Sleep(JournalWriter.MinInterval+TimeSpan.FromMilliseconds(20));
        w.Offer("e",80,P(5));Assert.Equal(3,w.Written);   // after the interval: written directly
        var (e,bad)=JournalWriter.Read(_path);
        Assert.Equal(0,bad);
        Assert.Equal(["a","d","e"],e.Select(x=>x.Stage));Assert.Equal([100L,90,80],e.Select(x=>x.Claimed));Assert.Equal([1L,2,3],e.Select(x=>x.Seq));
        Assert.Equal(4,e[1].Plan.GetProperty("sequence")[0].GetInt32());
    }

    [Fact]
    public void A_pending_entry_superseded_by_a_better_one_is_never_written()
    {
        var w=new JournalWriter(_path);
        w.Offer("a",100,P(1));w.Offer("b",90,P(2));w.Offer("c",80,P(3));w.FlushPending();
        var (e,_)=JournalWriter.Read(_path);
        Assert.Equal(["a","c"],e.Select(x=>x.Stage));
    }

    [Fact]
    public void Damaged_lines_are_counted_and_skipped()
    {
        var w=new JournalWriter(_path);w.Offer("good",10,P(1));
        var body=JsonSerializer.Serialize(new{seq=2,stage="x",claimed=5,plan=new{sequence=new[]{0}}});
        JournalWriter.WriteRaw(_path,body+"\t"+JournalWriter.Sha(body).Replace('a','b').Replace('0','1')+"\n");     // edited digest
        JournalWriter.WriteRaw(_path,body.Replace("\"x\"","\"y\"")+"\t"+JournalWriter.Sha(body)+"\n");           // edited body
        JournalWriter.WriteRaw(_path,"no tab at all\n");                                                           // garbage
        var nf="{\"seq\":3}";JournalWriter.WriteRaw(_path,nf+"\t"+JournalWriter.Sha(nf)+"\n");                     // digest ok, fields missing
        JournalWriter.WriteRaw(_path,"{\"seq\":4,\"stage\":\"torn");                                               // torn tail
        var r=JournalWriter.ReadDetailed(_path);
        Assert.Single(r.Entries);Assert.Equal("good",r.Entries[0].Stage);
        Assert.Equal(4,r.Corrupt);Assert.True(r.TornTail);   // the unterminated last line was never durably written: not 'corrupt'
    }

    [Fact]
    public void Equal_claims_are_not_improvements_and_the_hook_sees_every_write()
    {
        var w=new JournalWriter(_path);var seen=new List<int>();w.AfterWrite=n=>seen.Add(n);
        w.Offer("a",50,P(1));w.Offer("b",50,P(2));Thread.Sleep(JournalWriter.MinInterval+TimeSpan.FromMilliseconds(20));
        w.Offer("c",50,P(3));w.Offer("d",49,P(4));
        Assert.Equal([1,2],seen);Assert.Equal(["a","d"],JournalWriter.Read(_path).Entries.Select(e=>e.Stage));
        w.Offer("e",10,P(5));w.FlushPending();Assert.Equal([1,2,3],seen);
    }

    [Fact]
    public void A_journal_being_written_can_be_read_concurrently()
    {
        var w=new JournalWriter(_path);w.Offer("a",9,P(1));
        using var holder=new FileStream(_path,FileMode.Open,FileAccess.ReadWrite,FileShare.ReadWrite|FileShare.Delete);   // a writer still holding it
        var (e,bad)=JournalWriter.Read(_path);Assert.Single(e);Assert.Equal(0,bad);
        Assert.Equal(9,e[0].Claimed);Assert.Equal(1,e[0].Seq);
    }

    [Fact]
    public void A_missing_journal_is_empty_not_an_error()
    {
        var (e,bad)=JournalWriter.Read(_path+".none");Assert.Empty(e);Assert.Equal(0,bad);
    }

    [Fact]
    public void Offer_without_an_attached_journal_is_a_no_op()
    {
        Incumbent.Attach(null);Assert.False(Incumbent.Active);
        Incumbent.Offer("x",1,P(1));Incumbent.Flush();   // must not throw or write anywhere
    }
}
