using WowDi.Research.Sparse;
namespace WowDi.IndustrialPlanning;

public sealed record LinkedSolverReplay(StudyRun Run,int ReusedGroups,long ReusedTransitions,long ExecutedTransitions);
public sealed record LinkedCheckpointReplay(LinkedSolverReplay Resolve,string CacheStatus);
internal sealed record LinkedSolverSnapshot(string Schema,string Build,string Tenant,string Model,string Revision,int Groups,byte[] Suffix,Q?[] Tail,byte[][] Choices);

// The suffix is computed by this solver, never supplied by a caller. The
// revised proof is always checked from scratch by the independent verifier.
public sealed class LinkedSolverMemory
{
    private readonly byte[] suffix;
    private readonly Q?[] tail;
    private readonly byte[][] choices;
    private readonly int groups;
    private readonly string tenant,model,revision;
    public LinkedSolverReplay Baseline {get;}
    private LinkedSolverMemory(byte[] suffix,Q?[] tail,byte[][] choices,StudyData data,int groups,LinkedSolverReplay baseline)
    {
        this.suffix=suffix;this.tail=tail;this.choices=choices;this.groups=groups;
        tenant=data.TenantId;model=data.ModelId;revision=data.RevisionId;Baseline=baseline;
    }
    public const int MaximumCheckpointBytes=16*1024*1024;
    private const int MaximumCheckpointStates=100000;
    private static string BuildIdentity=>typeof(LinkedSolverMemory).Assembly.ManifestModule.ModuleVersionId.ToString("N")+":"+typeof(StudyVerifier).Assembly.ManifestModule.ModuleVersionId.ToString("N");

    // The serialized cache is never a proof. A restored table is merely a
    // producer hint; every accepted revised witness is independently replayed.
    public byte[] Export(CancellationToken ct=default)
    {
        ct.ThrowIfCancellationRequested();
        Admission.Require(tail.Length<=MaximumCheckpointStates,"Persistent checkpoint state budget.");
        var raw=StudyWire.Encode(new LinkedSolverSnapshot("wowdi.linked-solver-cache/1",BuildIdentity,tenant,model,revision,groups,suffix,tail,choices));
        Admission.Require(raw.Length<=MaximumCheckpointBytes,"Persistent checkpoint byte budget.");
        ct.ThrowIfCancellationRequested();
        return raw;
    }

    public static LinkedCheckpointReplay RestoreSolve(IndustrialStudy revised,byte[] raw,CancellationToken ct=default)
    {
        ct.ThrowIfCancellationRequested();
        Admission.Require(raw is {Length:>0 and <=MaximumCheckpointBytes},"Persistent checkpoint byte budget.");
        var snap=StudyWire.Decode<LinkedSolverSnapshot>(raw);
        var d=revised.Data;var p=LinkedCapacityProfile.Read(d);
        Admission.Require(revised.Readiness.CanOptimizeCost&&snap.Schema=="wowdi.linked-solver-cache/1"&&
            snap.Tenant==d.TenantId&&snap.Model==d.ModelId&&snap.Revision!=d.RevisionId,"Persistent checkpoint scope.");
        LinkedCheckpointReplay Cold(string status)=>new(LinkedCapacitySolver.SolveCore(revised,p,null,null,0,null,ct),status);
        if(snap.Build!=BuildIdentity||snap.Groups<1||snap.Groups>p.Groups.Length||
            snap.Suffix is null||!snap.Suffix.AsSpan().SequenceEqual(Suffix(d,p,snap.Groups)))
            return Cold("Incompatible");
        if(p.StateCount>MaximumCheckpointStates||snap.Tail is null||snap.Tail.Length!=p.StateCount||
            snap.Choices is null||snap.Choices.Length!=snap.Groups)return Cold("InvalidShape");
        int start=p.Groups.Length-snap.Groups;
        for(int i=0;i<snap.Groups;i++)
        {
            ct.ThrowIfCancellationRequested();
            var row=snap.Choices[i];
            if(row is null||row.Length!=p.StateCount||row.Any(x=>x>p.Groups[start+i].Length))
                return Cold("InvalidShape");
        }
        try
        {
            var result=LinkedCapacitySolver.SolveCore(revised,p,snap.Tail,snap.Choices,snap.Groups,null,ct);
            return new(result,"ReusedAndIndependentlyVerified");
        }
        catch(StudyException)
        {
            // A well-shaped malicious candidate can still be mathematically
            // wrong. Its failed replay must never be published.
            return Cold("CandidateRejected");
        }
    }
    private static byte[] Suffix(StudyData d,LinkedCapacityProfile p,int count)
    {
        var ids=p.Groups.TakeLast(count).SelectMany(g=>g).Select(a=>a.Activity).ToHashSet(StringComparer.Ordinal);
        return StudyWire.Encode(new{d.Schema,d.TenantId,d.ModelId,d.Currency,
            Capacities=d.Planning!.Capacities,d.Planning.LinkedCapacityProof,d.Planning.ReduceLinkedCapacity,NormalizedCapacities=p.Capacities,Divisors=p.Divisors,Orders=d.Orders.TakeLast(count).ToArray(),
            Activities=d.Planning.Activities.Where(a=>ids.Contains(a.Id)).ToArray()});
    }
    public static LinkedSolverMemory Capture(IndustrialStudy baseline,int suffixGroups,CancellationToken ct=default)
    {
        ct.ThrowIfCancellationRequested();
        var d=baseline.Data;var p=LinkedCapacityProfile.Read(d);
        Admission.Require(baseline.Readiness.CanOptimizeCost&&suffixGroups>=1&&suffixGroups<=p.Groups.Length,"Invalid solver suffix checkpoint.");
        Q?[]? savedTail=null;byte[][]? savedChoices=null;int boundary=p.Groups.Length-suffixGroups;
        var result=LinkedCapacitySolver.SolveCore(baseline,p,null,null,0,(i,t,c)=>{
            if(i==boundary){savedTail=t.ToArray();savedChoices=c.Skip(i).Select(a=>a.ToArray()).ToArray();}
        },ct);
        return new(Suffix(d,p,suffixGroups),savedTail!,savedChoices!,d,suffixGroups,result);
    }
    public LinkedSolverReplay Solve(IndustrialStudy revised,CancellationToken ct=default)
    {
        ct.ThrowIfCancellationRequested();
        var d=revised.Data;var p=LinkedCapacityProfile.Read(d);
        Admission.Require(revised.Readiness.CanOptimizeCost&&d.TenantId==tenant&&d.ModelId==model&&d.RevisionId!=revision,"Solver memory revision or tenant scope.");
        bool reuse=groups<=p.Groups.Length&&suffix.AsSpan().SequenceEqual(Suffix(d,p,groups));
        return LinkedCapacitySolver.SolveCore(revised,p,reuse?tail:null,reuse?choices:null,reuse?groups:0,null,ct);
    }
}
