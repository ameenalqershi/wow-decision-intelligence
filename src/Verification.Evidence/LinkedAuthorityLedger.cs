using Microsoft.Data.Sqlite;
using WowDi.IndustrialPlanning;

namespace WowDi.Verification.Evidence;

// Host-owned local authority. Never accept database paths or publication
// permissions from an untrusted client. This is not a distributed fence.
public sealed class LinkedAuthorityLedger
{
    private const int AppId=1464093001;
    private readonly string connection;
    public const string Genesis="genesis";
    public const int MaximumGenerations=4096;
    private LinkedAuthorityLedger(string path)
    {
        connection=new SqliteConnectionStringBuilder{DataSource=Path.GetFullPath(path),Mode=SqliteOpenMode.ReadWrite,Pooling=false,DefaultTimeout=2}.ToString();
    }
    public static LinkedAuthorityLedger Initialize(string path)
    {
        // Never silently create/reset the authority while opening an old cache.
        var options=new FileStreamOptions{Mode=FileMode.CreateNew,Access=FileAccess.Write,Share=FileShare.None};
        if(!OperatingSystem.IsWindows())options.UnixCreateMode=UnixFileMode.UserRead|UnixFileMode.UserWrite;
        using(new FileStream(path,options)){}
        var ledger=new LinkedAuthorityLedger(path);
        using var db=ledger.Open();using var tx=db.BeginTransaction(deferred:false);
        using var c=Command(tx,$"""
            CREATE TABLE authority(
              tenant TEXT NOT NULL,model TEXT NOT NULL,generation INTEGER NOT NULL,
              baseline_revision TEXT NOT NULL,target_revision TEXT NOT NULL,target_sha TEXT NOT NULL,
              digest TEXT NOT NULL,previous TEXT NOT NULL,document BLOB NOT NULL,
              PRIMARY KEY(tenant,model,generation),
              UNIQUE(tenant,model,target_revision),UNIQUE(tenant,model,digest),
              CHECK(generation BETWEEN 1 AND {MaximumGenerations}),
              CHECK(length(document) BETWEEN 1 AND {LinkedRevisionReplay.MaximumAuthorityBytes}),
              CHECK(length(digest)=64 AND length(target_sha)=64)
            ) STRICT;
            CREATE TRIGGER authority_no_update BEFORE UPDATE ON authority
            BEGIN SELECT RAISE(ABORT,'immutable authority'); END;
            CREATE TRIGGER authority_no_delete BEFORE DELETE ON authority
            BEGIN SELECT RAISE(ABORT,'immutable authority'); END;
            PRAGMA application_id={AppId}; PRAGMA user_version=1;
            """);
        c.ExecuteNonQuery();tx.Commit();return ledger;
    }
    public static LinkedAuthorityLedger OpenExisting(string path)=>new(path);
    private SqliteConnection Open()
    {
        var db=new SqliteConnection(connection);
        try{db.Open();return db;}catch{db.Dispose();throw;}
    }
    private static SqliteCommand Command(SqliteTransaction tx,string sql,string? tenant=null,string? model=null)
    {
        var c=tx.Connection!.CreateCommand();c.Transaction=tx;c.CommandText=sql;
        if(tenant is not null)c.Parameters.AddWithValue("$t",tenant);
        if(model is not null)c.Parameters.AddWithValue("$m",model);
        return c;
    }
    private static void Require(bool ok,string reason){if(!ok)throw new StudyException(reason);}
    private static void Identity(SqliteTransaction tx)
    {
        using var app=Command(tx,"PRAGMA application_id");using var version=Command(tx,"PRAGMA user_version");
        Require((long)app.ExecuteScalar()! ==AppId&&(long)version.ExecuteScalar()! ==1,"Authority store identity.");
    }
    private sealed record Entry(LinkedRevisionAuthority Authority,string Digest,byte[] Raw);
    private static Entry? Head(SqliteTransaction tx,string tenant,string model)
    {
        using var c=Command(tx,"SELECT generation,baseline_revision,target_revision,target_sha,digest,previous,document FROM authority WHERE tenant=$t AND model=$m ORDER BY generation DESC LIMIT 1",tenant,model);
        using var r=c.ExecuteReader();if(!r.Read())return null;
        var raw=(byte[])r[6];Require(raw.Length is >0 and <=LinkedRevisionReplay.MaximumAuthorityBytes,"Stored authority size.");
        var a=StudyWire.Decode<LinkedRevisionAuthority>(raw);string digest=r.GetString(4);
        Require(StudyWire.Hash(raw)==digest&&a.Schema=="wowdi.linked-revision-authority/1"&&a.TenantId==tenant&&a.ModelId==model&&
            a.Generation==r.GetInt64(0)&&a.BaselineRevisionId==r.GetString(1)&&a.TargetRevisionId==r.GetString(2)&&a.TargetSourceSha256==r.GetString(3),"Stored authority identity.");
        string previous=r.GetString(5);r.Close();
        using var prior=Command(tx,"SELECT digest,target_revision,target_sha FROM authority WHERE tenant=$t AND model=$m AND generation=$g",tenant,model);
        prior.Parameters.AddWithValue("$g",a.Generation-1);using var p=prior.ExecuteReader();
        if(a.Generation==1)Require(previous==Genesis&&!p.Read(),"Authority genesis mismatch.");
        else Require(p.Read()&&p.GetString(0)==previous&&p.GetString(1)==a.BaselineRevisionId&&p.GetString(2)==a.BaselineSourceSha256,"Authority chain mismatch.");
        return new(a,digest,raw);
    }
    public AuthorizedLinkedReplay Advance(string trustedTenant,string expectedHead,IndustrialStudy baseline,IndustrialStudy target,
        StudyEvidence proof,byte[] snapshot,int prefixGroups,CancellationToken ct=default)
    {
        ct.ThrowIfCancellationRequested();
        Require(snapshot.Length is >0 and <=VerifiedLinkedSnapshot.MaximumBytes,"Snapshot byte budget.");
        var old=baseline;var next=target;var memory=snapshot.ToArray();
        Require(old.TenantId==trustedTenant&&next.TenantId==trustedTenant&&old.ModelId==next.ModelId&&old.RevisionId!=next.RevisionId,"Authority scope.");
        using var db=Open();using var tx=db.BeginTransaction(deferred:false);Identity(tx);
        var head=Head(tx,trustedTenant,old.ModelId);
        Require(expectedHead==(head?.Digest??Genesis),"Authority compare-and-swap conflict.");
        if(head is not null)Require(head.Authority.TargetRevisionId==old.RevisionId&&head.Authority.TargetSourceSha256==baseline.SourceSha256,"Baseline is not current.");
        long generation=(head?.Authority.Generation??0)+1;
        Require(generation<=MaximumGenerations,"Authority generation budget.");
        using(var seen=Command(tx,"SELECT count(*) FROM authority WHERE tenant=$t AND model=$m AND (target_revision=$r OR baseline_revision=$r)",trustedTenant,old.ModelId))
        {
            seen.Parameters.AddWithValue("$r",next.RevisionId);
            Require((long)seen.ExecuteScalar()! ==0,"Revision was already used.");
        }
        var a=new LinkedRevisionAuthority("wowdi.linked-revision-authority/1",trustedTenant,old.ModelId,generation,old.RevisionId,baseline.SourceSha256,next.RevisionId,target.SourceSha256,StudyWire.Hash(memory),prefixGroups);
        var raw=StudyWire.Encode(a);var digest=StudyWire.Hash(raw);
        var result=LinkedRevisionReplay.Replay(baseline,target,proof,memory,raw,trustedTenant,digest,ct);
        using var insert=Command(tx,"INSERT INTO authority VALUES($t,$m,$g,$b,$r,$sha,$d,$prev,$doc)",trustedTenant,old.ModelId);
        insert.Parameters.AddWithValue("$g",generation);insert.Parameters.AddWithValue("$b",old.RevisionId);
        insert.Parameters.AddWithValue("$r",next.RevisionId);insert.Parameters.AddWithValue("$sha",target.SourceSha256);
        insert.Parameters.AddWithValue("$d",digest);insert.Parameters.AddWithValue("$prev",expectedHead);insert.Parameters.AddWithValue("$doc",raw);
        insert.ExecuteNonQuery();ct.ThrowIfCancellationRequested();tx.Commit();return result;
    }
    public AuthorizedLinkedReplay ReplayCurrent(string trustedTenant,IndustrialStudy baseline,IndustrialStudy target,
        StudyEvidence proof,byte[] snapshot,string? externalCurrentPin=null,CancellationToken ct=default)
    {
        ct.ThrowIfCancellationRequested();
        Require(target.TenantId==trustedTenant&&baseline.TenantId==trustedTenant,"Authority scope.");
        // Hold the local write reservation through verification, so a competing
        // advance cannot move the head during this operation. The returned
        // verdict is current at this transaction, not a lease for later use.
        using var db=Open();using var tx=db.BeginTransaction(deferred:false);Identity(tx);
        var head=Head(tx,trustedTenant,target.ModelId)??throw new StudyException("No current authority.");
        Require(externalCurrentPin is null||externalCurrentPin==head.Digest,"External current pin mismatch.");
        var result=LinkedRevisionReplay.Replay(baseline,target,proof,snapshot,head.Raw,trustedTenant,head.Digest,ct);
        ct.ThrowIfCancellationRequested();tx.Commit();return result;
    }
}
