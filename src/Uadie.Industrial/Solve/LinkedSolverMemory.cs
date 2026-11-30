using WowDi.Research.Sparse;
namespace WowDi.IndustrialPlanning;

public sealed record LinkedSolverReplay(StudyRun Run,int ReusedGroups,long ReusedTransitions,long ExecutedTransitions);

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
    private static byte[] Suffix(StudyData d,LinkedCapacityProfile p,int count)
    {
        var ids=p.Groups.TakeLast(count).SelectMany(g=>g).Select(a=>a.Activity).ToHashSet(StringComparer.Ordinal);
        return StudyWire.Encode(new{d.Schema,d.TenantId,d.ModelId,d.Currency,
            Capacities=d.Planning!.Capacities,Orders=d.Orders.TakeLast(count).ToArray(),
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
