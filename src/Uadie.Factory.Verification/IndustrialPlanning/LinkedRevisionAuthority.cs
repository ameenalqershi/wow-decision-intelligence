namespace WowDi.IndustrialPlanning;

// The trusted host pins the exact CURRENT authority digest out of band.
// The authority file and all other files may be supplied by an untrusted store.
// A generation is audit metadata, not a self-authenticating freshness oracle.
public sealed record LinkedRevisionAuthority(string Schema,string TenantId,string ModelId,long Generation,
    string BaselineRevisionId,string BaselineSourceSha256,string TargetRevisionId,string TargetSourceSha256,
    string SnapshotSha256,int PrefixGroups);

public sealed record AuthorizedLinkedReplay(long Generation,string AuthoritySha256,LinkedSnapshotReplay Result);

public static class LinkedRevisionReplay
{
    public const int MaximumAuthorityBytes=16384;
    public static AuthorizedLinkedReplay Replay(IndustrialStudy baseline,IndustrialStudy target,StudyEvidence proof,
        byte[] snapshot,byte[] authority,string trustedTenant,string currentAuthoritySha256,CancellationToken ct=default)
    {
        ct.ThrowIfCancellationRequested();
        Admission.Require(authority.Length is >0 and <=MaximumAuthorityBytes&&
            snapshot.Length is >0 and <=VerifiedLinkedSnapshot.MaximumBytes,"Authority or snapshot byte budget.");
        // Freeze the caller buffers before hashing/parsing/verification.
        var raw=authority.ToArray();var memory=snapshot.ToArray();
        string digest=StudyWire.Hash(raw);
        Admission.Require(currentAuthoritySha256==digest,"Authority is not the current host-pinned document.");
        var a=StudyWire.Decode<LinkedRevisionAuthority>(raw);
        var old=baseline.Data;var next=target.Data;
        Admission.Require(a.Schema=="wowdi.linked-revision-authority/1"&&a.Generation>0&&
            a.TenantId==trustedTenant&&old.TenantId==trustedTenant&&next.TenantId==trustedTenant&&
            a.ModelId==old.ModelId&&a.ModelId==next.ModelId&&
            a.BaselineRevisionId==old.RevisionId&&a.TargetRevisionId==next.RevisionId&&old.RevisionId!=next.RevisionId&&
            a.BaselineSourceSha256==baseline.SourceSha256&&a.TargetSourceSha256==target.SourceSha256&&
            a.SnapshotSha256==StudyWire.Hash(memory)&&a.PrefixGroups is >=1 and <=2048,
            "Authority source, snapshot or revision scope mismatch.");
        var result=VerifiedLinkedSnapshot.RestoreReplay(baseline,target,proof,memory,trustedTenant,a.PrefixGroups,ct);
        return new(a.Generation,digest,result);
    }
}
