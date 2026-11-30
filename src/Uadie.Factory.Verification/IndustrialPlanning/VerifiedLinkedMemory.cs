using WowDi.Research.Sparse;
namespace WowDi.IndustrialPlanning;

public sealed record LinkedMemoryReplay(StudyVerdict Verdict,int ReusedGroups,long ReusedTransitions,long ExecutedTransitions);

// A process-local verifier-owned snapshot, never constructed from a serialized
// cache, caller-supplied frontier, or claimed checksum. One checkpoint per object
// bounds memory. All subsequent replays compare exact prefix source semantics.
public sealed class VerifiedLinkedMemory
{
    private readonly byte[] prefix;
    private readonly Dictionary<int,Q> frontier;
    private readonly string tenant,model,revision;
    private readonly int groups;
    private readonly long transitions;
    public StudyVerdict BaselineVerdict {get;}
    private VerifiedLinkedMemory(byte[] prefix,Dictionary<int,Q> frontier,StudyData d,int groups,long transitions,StudyVerdict verdict)
    {
        this.prefix=prefix;this.frontier=frontier;tenant=d.TenantId;model=d.ModelId;revision=d.RevisionId;
        this.groups=groups;this.transitions=transitions;BaselineVerdict=verdict;
    }

    internal static byte[] Prefix(StudyData d,LinkedCapacityProfile profile,int groups)
    {
        var ids=profile.Groups.Take(groups).SelectMany(g=>g).Select(a=>a.Activity).ToHashSet(StringComparer.Ordinal);
        // Preserve ordered original capacity rows, order rows and all original
        // activity definitions in the prefix, including nonobjective metadata.
        return StudyWire.Encode(new{d.Schema,d.TenantId,d.ModelId,d.Currency,
            Capacities=d.Planning!.Capacities,d.Planning.LinkedCapacityProof,d.Planning.ReduceLinkedCapacity,NormalizedCapacities=profile.Capacities,Divisors=profile.Divisors,Orders=d.Orders.Take(groups).ToArray(),
            Activities=d.Planning.Activities.Where(a=>ids.Contains(a.Id)).ToArray()});
    }

    public static VerifiedLinkedMemory Capture(IndustrialStudy baseline,StudyEvidence proof,int prefixGroups,CancellationToken ct=default)
    {
        ct.ThrowIfCancellationRequested();
        var p=LinkedCapacityProfile.Read(baseline.Data);
        Admission.Require(prefixGroups>=1&&prefixGroups<=p.Groups.Length,"Invalid linked memory checkpoint.");
        Dictionary<int,Q>? checkpoint=null;long work=0;
        var verdict=LinkedCapacityProfile.ReplayCore(baseline,proof,p,0,null,0,(i,states,n)=>{
            if(i==prefixGroups){checkpoint=new(states);work=n;}
        },ct);
        return new(Prefix(baseline.Data,p,prefixGroups),checkpoint!,baseline.Data,prefixGroups,work,verdict);
    }

    internal LinkedSnapshotState[] States()=>frontier.OrderBy(x=>x.Key).Select(x=>new LinkedSnapshotState(x.Key,x.Value)).ToArray();
    internal long Transitions=>transitions;

    public LinkedMemoryReplay Replay(IndustrialStudy revised,StudyEvidence proof,CancellationToken ct=default)
    {
        ct.ThrowIfCancellationRequested();
        var d=revised.Data;
        Admission.Require(d.TenantId==tenant&&d.ModelId==model&&d.RevisionId!=revision,"Linked memory revision or tenant scope.");
        var p=LinkedCapacityProfile.Read(d);
        bool reuse=groups<=p.Groups.Length&&prefix.AsSpan().SequenceEqual(Prefix(d,p,groups));
        long reused=reuse?transitions:0;
        var verdict=LinkedCapacityProfile.ReplayCore(revised,proof,p,reuse?groups:0,reuse?frontier:null,reused,null,ct);
        return new(verdict,reuse?groups:0,reused,verdict.CheckedAssignments!.Value-reused);
    }
}
