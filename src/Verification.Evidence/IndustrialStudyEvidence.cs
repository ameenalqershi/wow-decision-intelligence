using System.Collections.Immutable;
using Microsoft.Data.Sqlite;
using WowDi.IndustrialPlanning;
using WowDi.Uadie.Factory.Verification;

namespace WowDi.Verification.Evidence;

// Separate S10 profile: the industrial source is not silently truncated to two-period UDIR.
// A host supplies the trusted tenant and run identity. The certificate proves mathematics,
// not the fact that a specific solver process ran. Source replay must use the original ERP
// bundle when ERP lineage is present; the database stores the normalized, exact study bytes.
public sealed record IndustrialEvidenceKey(string TenantId,string ModelId,string RevisionId,string RunId,string EvidenceId);
public sealed record IndustrialEvidenceManifest(string Profile,string TenantId,string ModelId,string RevisionId,string RunId,
    string SourceSha256,string ProofSha256,string VerdictSha256,string VerifierBuildSha256);
public sealed partial class IndustrialStudyEvidence
{
    public const string Profile="wowdi.s10/industrial-study/1";
    public const int MaximumTotalBytes=128*1024*1024;
    public IndustrialEvidenceManifest Manifest{get;}
    public IndustrialEvidenceKey Key{get;}
    public StudyVerdict Verdict{get;}
    public ImmutableArray<byte> Source{get;}
    public ImmutableArray<byte> Proof{get;}
    public ImmutableArray<byte> Assessment{get;}
    private IndustrialStudyEvidence(IndustrialEvidenceManifest manifest,byte[] source,byte[] proof,byte[] assessment,StudyVerdict verdict)
    {
        Manifest=manifest;
        Key=new(manifest.TenantId,manifest.ModelId,manifest.RevisionId,manifest.RunId,StudyWire.Hash(StudyWire.Encode(manifest)));
        Source=[..source];Proof=[..proof];Assessment=[..assessment];Verdict=verdict;
    }
    public static IndustrialStudyEvidence Capture(string trustedTenant,string runId,ReadOnlyMemory<byte> source,ReadOnlyMemory<byte> proof,CancellationToken ct=default)
    {
        ct.ThrowIfCancellationRequested();
        if(!EvidenceRecord.Id(trustedTenant)||!EvidenceRecord.Id(runId)||source.Length<1||proof.Length<1||
            (long)source.Length+proof.Length>MaximumTotalBytes)throw EvidenceRecord.Error("industrialScopeOrSize");
        var raw=source.ToArray();var certificate=proof.ToArray();
        var study=IndustrialStudy.Read(raw);var witness=StudyWire.Decode<StudyEvidence>(certificate);
        if(witness.TenantId!=trustedTenant||!EvidenceRecord.Id(witness.ModelId)||!EvidenceRecord.Id(witness.RevisionId))throw EvidenceRecord.Error("scope");
        var verdict=StudyVerifier.Verify(study,witness,ct);
        var assessment=StudyWire.Encode(verdict);
        if((long)raw.Length+certificate.Length+assessment.Length>MaximumTotalBytes)throw EvidenceRecord.Error("industrialSize");
        var manifest=new IndustrialEvidenceManifest(Profile,witness.TenantId,witness.ModelId,witness.RevisionId,runId,
            study.SourceSha256,StudyWire.Hash(certificate),StudyWire.Hash(assessment),FactoryProfile.ArtifactSha256());
        ct.ThrowIfCancellationRequested();
        return new(manifest,raw,certificate,assessment,verdict);
    }
}
public sealed class SqliteIndustrialEvidenceStore
{
    private const int ApplicationId=1464092998;
    private readonly string connection;
    public SqliteIndustrialEvidenceStore(string databasePath)
    {
        connection=new SqliteConnectionStringBuilder{DataSource=Path.GetFullPath(databasePath),Pooling=false,ForeignKeys=true,DefaultTimeout=15}.ToString();
        using var db=Open();using var tx=db.BeginTransaction(deferred:false);
        long Scalar(string sql){using var c=Command(tx,sql);return (long)c.ExecuteScalar()!;}
        long app=Scalar("PRAGMA application_id"),version=Scalar("PRAGMA user_version");
        if(app==0&&version==0)
        {
            if(Scalar("SELECT count(*) FROM sqlite_schema WHERE name NOT LIKE 'sqlite_%'")!=0)throw EvidenceRecord.Error("industrialStoreIdentity");
            using var create=Command(tx,$"""
                CREATE TABLE industrial_evidence(
                  tenant TEXT NOT NULL, model TEXT NOT NULL, revision TEXT NOT NULL, run TEXT NOT NULL,
                  id TEXT NOT NULL CHECK(length(id)=64 AND id NOT GLOB '*[^0-9a-f]*'),
                  manifest BLOB NOT NULL, source BLOB NOT NULL, proof BLOB NOT NULL, assessment BLOB NOT NULL,
                  PRIMARY KEY(tenant,model,revision,run),
                  UNIQUE(tenant,model,revision,id),
                  CHECK(length(manifest) BETWEEN 1 AND 4096 AND length(source)>0 AND length(proof)>0 AND length(assessment)>0
                      AND length(source)+length(proof)+length(assessment)<={IndustrialStudyEvidence.MaximumTotalBytes})
                ) STRICT;
                CREATE TRIGGER industrial_evidence_no_update BEFORE UPDATE ON industrial_evidence BEGIN SELECT RAISE(ABORT,'immutable evidence'); END;
                CREATE TRIGGER industrial_evidence_no_delete BEFORE DELETE ON industrial_evidence BEGIN SELECT RAISE(ABORT,'immutable evidence'); END;
                PRAGMA application_id={ApplicationId}; PRAGMA user_version=1;
                """);
            create.ExecuteNonQuery();
        }
        else if(app!=ApplicationId||version!=1)throw EvidenceRecord.Error("industrialStoreIdentity");
        tx.Commit();
    }
    public IndustrialEvidenceKey Save(string trustedTenant,IndustrialStudyEvidence evidence,CancellationToken ct=default)
    {
        ct.ThrowIfCancellationRequested();
        var verified=IndustrialStudyEvidence.Rebuild(evidence.Manifest.Profile,trustedTenant,evidence.Key.RunId,evidence.Source.ToArray(),evidence.Proof.ToArray(),ct);
        if(verified.Key!=evidence.Key)throw EvidenceRecord.Error("industrialEvidenceMismatch");
        using var db=Open();using var tx=db.BeginTransaction(deferred:false);
        using var c=Command(tx,"""
            INSERT INTO industrial_evidence(tenant,model,revision,run,id,manifest,source,proof,assessment)
            VALUES($tenant,$model,$revision,$run,$id,$manifest,$source,$proof,$assessment)
            ON CONFLICT(tenant,model,revision,run) DO NOTHING
            """,verified.Key);
        c.Parameters.AddWithValue("$id",verified.Key.EvidenceId);
        c.Parameters.AddWithValue("$manifest",StudyWire.Encode(verified.Manifest));
        c.Parameters.AddWithValue("$source",verified.Source.ToArray());c.Parameters.AddWithValue("$proof",verified.Proof.ToArray());
        c.Parameters.AddWithValue("$assessment",verified.Assessment.ToArray());
        if(c.ExecuteNonQuery()==0)
        {
            var prior=Load(tx,verified.Key,verified.Source.ToArray(),ct);
            if(prior is null||prior.Key!=verified.Key)throw EvidenceRecord.Error("industrialRunConflict");
        }
        ct.ThrowIfCancellationRequested();tx.Commit();return verified.Key;
    }
    // Caller supplies exact original source (re-imported ERP for ERP studies) and expected identity.
    // No assessment is accepted from the database merely because its digest matches.
    public IndustrialStudyEvidence? Find(string trustedTenant,IndustrialEvidenceKey key,ReadOnlyMemory<byte> expectedSource,CancellationToken ct=default)
    {
        if(key.TenantId!=trustedTenant||!EvidenceRecord.Id(trustedTenant)||!EvidenceRecord.Id(key.ModelId)||!EvidenceRecord.Id(key.RevisionId)||
            !EvidenceRecord.Id(key.RunId)||!EvidenceRecord.Digest(key.EvidenceId))throw EvidenceRecord.Error("scope");
        ct.ThrowIfCancellationRequested();
        using var db=Open();using var tx=db.BeginTransaction(deferred:true);
        if(expectedSource.Length<1||expectedSource.Length>IndustrialStudyEvidence.MaximumTotalBytes)throw EvidenceRecord.Error("industrialSize");
        var record=Load(tx,key,expectedSource.ToArray(),ct);tx.Commit();return record;
    }
    private static IndustrialStudyEvidence? Load(SqliteTransaction tx,IndustrialEvidenceKey key,ReadOnlyMemory<byte> expectedSource,CancellationToken ct)
    {
        using var c=Command(tx,"SELECT id,manifest,source,proof,assessment FROM industrial_evidence WHERE tenant=$tenant AND model=$model AND revision=$revision AND run=$run",key);
        using var r=c.ExecuteReader();if(!r.Read())return null;
        if(r.GetString(0)!=key.EvidenceId)throw EvidenceRecord.Error("industrialRunConflict");
        long size=0;for(int i=1;i<=4;i++){long length=r.GetBytes(i,0,null,0,0);if(length<1||i==1&&length>4096||i>1&&length>IndustrialStudyEvidence.MaximumTotalBytes-size)throw EvidenceRecord.Error("industrialSize");if(i>1)size+=length;}
        var manifest=(byte[])r[1];var source=(byte[])r[2];var proof=(byte[])r[3];var assessment=(byte[])r[4];
        if(!expectedSource.Span.SequenceEqual(source)||StudyWire.Hash(manifest)!=key.EvidenceId)throw EvidenceRecord.Error("industrialSourceOrDigest");
        var profile=StudyWire.Decode<IndustrialEvidenceManifest>(manifest).Profile;
        var replay=IndustrialStudyEvidence.Rebuild(profile,key.TenantId,key.RunId,source,proof,ct);
        if(replay.Key!=key||!StudyWire.Encode(replay.Manifest).AsSpan().SequenceEqual(manifest)||!replay.Assessment.AsSpan().SequenceEqual(assessment))
            throw EvidenceRecord.Error("industrialReplayMismatch");
        return replay;
    }
    private SqliteConnection Open(){var db=new SqliteConnection(connection);try{db.Open();return db;}catch{db.Dispose();throw;}}
    private static SqliteCommand Command(SqliteTransaction tx,string sql,IndustrialEvidenceKey? key=null)
    {
        var c=tx.Connection!.CreateCommand();c.Transaction=tx;c.CommandText=sql;
        if(key is not null)
        {
            c.Parameters.AddWithValue("$tenant",key.TenantId);c.Parameters.AddWithValue("$model",key.ModelId);
            c.Parameters.AddWithValue("$revision",key.RevisionId);c.Parameters.AddWithValue("$run",key.RunId);
        }
        return c;
    }
}
