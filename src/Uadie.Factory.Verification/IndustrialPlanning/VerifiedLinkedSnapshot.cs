using WowDi.Research.Sparse;
namespace WowDi.IndustrialPlanning;

public sealed record LinkedSnapshotState(int State,Q Cost);
public sealed record LinkedSnapshot(string Schema,string VerifierBuild,string TenantId,string ModelId,string RevisionId,
    string SourceSha256,int PrefixGroups,long Transitions,LinkedSnapshotState[] States);
public sealed record LinkedSnapshotReplay(LinkedMemoryReplay Replay,long RevalidatedTransitions,int SnapshotBytes,bool PrefixMatched);

// A disk snapshot is untrusted mathematical data. Restoring it never imports
// a bound, an approval, or a trusted verdict from a previous process.
public static class VerifiedLinkedSnapshot
{
    public const int MaximumBytes=8*1024*1024;
    public const int MaximumStates=32768;
    private const string Schema="wowdi.verified-linked-snapshot/1";
    private static string Build=>typeof(VerifiedLinkedSnapshot).Module.ModuleVersionId.ToString("D");

    public static byte[] Capture(IndustrialStudy baseline,StudyEvidence proof,string trustedTenant,int prefixGroups,CancellationToken ct=default)
    {
        ct.ThrowIfCancellationRequested();
        var d=baseline.Data;
        Admission.Require(trustedTenant==d.TenantId,"Snapshot tenant scope.");
        var memory=VerifiedLinkedMemory.Capture(baseline,proof,prefixGroups,ct);
        var states=memory.States();
        if(states.Length>MaximumStates)throw new NotSupportedException("Snapshot state budget.");
        var raw=StudyWire.Encode(new LinkedSnapshot(Schema,Build,d.TenantId,d.ModelId,d.RevisionId,baseline.SourceSha256,prefixGroups,memory.Transitions,states));
        if(raw.Length>MaximumBytes)throw new NotSupportedException("Snapshot byte budget.");
        ct.ThrowIfCancellationRequested();
        return raw;
    }

    public static LinkedSnapshotReplay RestoreReplay(IndustrialStudy baseline,IndustrialStudy revised,StudyEvidence proof,
        byte[] raw,string trustedTenant,int expectedPrefixGroups,CancellationToken ct=default)
    {
        Admission.Require(revised.Data.TenantId==trustedTenant,"Snapshot tenant scope.");
        var restored=Restore(baseline,raw,trustedTenant,expectedPrefixGroups,ct);
        var replay=restored.Replay(revised,proof,ct);
        return new(replay,restored.RevalidatedTransitions,raw.Length,replay.ReusedGroups!=0);
    }

    public static RestoredMemory Restore(IndustrialStudy baseline,byte[] raw,string trustedTenant,int expectedPrefixGroups,CancellationToken ct=default)
    {
        ct.ThrowIfCancellationRequested();
        Admission.Require(raw.Length is >0 and <=MaximumBytes,"Snapshot byte budget.");
        var snapshot=StudyWire.Decode<LinkedSnapshot>(raw);
        var d=baseline.Data;
        Admission.Require(snapshot.Schema==Schema&&snapshot.VerifierBuild==Build&&
            trustedTenant==d.TenantId&&snapshot.TenantId==trustedTenant&&
            snapshot.ModelId==d.ModelId&&snapshot.RevisionId==d.RevisionId&&snapshot.SourceSha256==baseline.SourceSha256&&
            snapshot.PrefixGroups==expectedPrefixGroups&&snapshot.States is {Length:<=MaximumStates},
            "Snapshot build, identity or expected checkpoint mismatch.");
        var old=LinkedCapacityProfile.Read(d);
        int count=snapshot.PrefixGroups;
        Admission.Require(count>=1&&count<=old.Groups.Length,"Snapshot prefix scope.");
        // Recompute all reachable states and minimum cost, not only entries
        // present in the file. Missing or extra states are mathematical errors.
        long work=0;
        var exact=LinkedCapacityProfile.Advance(old,0,count,new(){{0,Q.Zero}},ref work,null,ct);
        Admission.Require(exact.Count==snapshot.States!.Length&&work==snapshot.Transitions,"Snapshot coverage or transition mismatch.");
        int previous=-1;
        foreach(var item in snapshot.States)
        {
            ct.ThrowIfCancellationRequested();
            Admission.Require(item is not null&&item.State>previous&&item.State<old.StateCount&&
                exact.TryGetValue(item.State,out var cost)&&cost==item.Cost,"Snapshot state or cost mismatch.");
            previous=item!.State;
        }
        return new RestoredMemory(VerifiedLinkedMemory.Prefix(d,old,count),exact,d.TenantId,d.ModelId,d.RevisionId,count,work);
    }

    // Only Restore may construct this handle. No external mutable table is exposed.
    public sealed class RestoredMemory
    {
        private readonly byte[] prefix;
        private readonly Dictionary<int,Q> states;
        private readonly string tenant,model,revision;
        private readonly int count;
        public long RevalidatedTransitions {get;}
        internal RestoredMemory(byte[] prefix,Dictionary<int,Q> states,string tenant,string model,string revision,int count,long work)
        {
            this.prefix=prefix;this.states=states;this.tenant=tenant;this.model=model;this.revision=revision;this.count=count;
            RevalidatedTransitions=work;
        }
        public LinkedMemoryReplay Replay(IndustrialStudy revised,StudyEvidence proof,CancellationToken ct=default)
        {
            ct.ThrowIfCancellationRequested();
            var d=revised.Data;
            Admission.Require(d.TenantId==tenant&&d.ModelId==model&&d.RevisionId!=revision,"Snapshot revised identity mismatch.");
            var p=LinkedCapacityProfile.Read(d);
            bool reuse=count<=p.Groups.Length&&prefix.AsSpan().SequenceEqual(VerifiedLinkedMemory.Prefix(d,p,count));
            long reused=reuse?RevalidatedTransitions:0;
            var verdict=LinkedCapacityProfile.ReplayCore(revised,proof,p,reuse?count:0,reuse?states:null,reused,null,ct);
            return new(verdict,reuse?count:0,reused,verdict.CheckedAssignments!.Value-reused);
        }
    }
}
