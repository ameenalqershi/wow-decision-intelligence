using WowDi.Research.Sparse;
namespace WowDi.IndustrialPlanning;

public sealed record StudyComponentProof(int Index,StudyEvidence Evidence);

// Original-source connectivity, including every possible nonzero coupling.
// The producer cannot supply the partition or edit any component constraints.
internal static class StudyComponents
{
    internal static IndustrialStudy[]? Discover(StudyData d,CancellationToken ct)
    {
        var p=d.Planning;
        if(p is null||p.LinkedCapacityProof==true||d.TraceLots==true||(d.Lots?.Length??0)!=0||
            p.Activities.Length is <=256 or >4096||d.Orders.Length>4096||!p.Activities.Any(a=>a.Integer)||
            (p.Budgets?.Length??0)>64||(p.Metrics?.Length??0)>32||
            p.Activities.Sum(a=>(long)a.Flows.Length+(a.Uses?.Length??0)+(a.Costs?.Count??0))>65536)return null;
        int n=d.Orders.Length, size=n+p.Activities.Length;
        int[] parent=Enumerable.Range(0,size).ToArray();
        int Root(int i){while(parent[i]!=i){parent[i]=parent[parent[i]];i=parent[i];}return i;}
        var owner=new Dictionary<string,int>(StringComparer.Ordinal);
        void Connect(int i,string row){if(owner.TryGetValue(row,out int j))parent[Root(i)]=Root(j);else owner.Add(row,i);}
        var budgets=p.Budgets??[];var metrics=p.Metrics??[];
        for(int i=0;i<n;i++)
        {
            ct.ThrowIfCancellationRequested();
            var o=d.Orders[i];
            Connect(i,Keys.Material(o));
            if(o.ShortfallPenalty is {} penalty&&penalty!=0)
                foreach(var b in budgets)if(b.Covers(o.Day)&&b.Categories.Contains("shortfall",StringComparer.Ordinal))Connect(i,Keys.Budget(b.Id));
        }
        for(int j=0;j<p.Activities.Length;j++)
        {
            ct.ThrowIfCancellationRequested();
            var a=p.Activities[j];int i=n+j;
            foreach(var f in a.Flows)Connect(i,Keys.Material(f));
            foreach(var u in a.Uses??[])Connect(i,Keys.Resource(u.Resource,u.Day));
            foreach(var b in budgets)if(b.Covers(a.Day)&&(a.Costs??[]).Any(kv=>kv.Value!=0&&b.Categories.Contains(kv.Key,StringComparer.Ordinal)))Connect(i,Keys.Budget(b.Id));
            foreach(var m in metrics)if(m.Limit is not null&&m.Rates[a.Id]!=0)Connect(i,Keys.Metric(m.Id));
        }
        var groups=Enumerable.Range(0,size).GroupBy(Root).Select(g=>g.ToArray()).ToArray();
        if(groups.Length is <2 or >256||groups.Any(g=>g.Count(i=>i<n)==0||g.Count(i=>i>=n)>256||g.Count(i=>i<n)>256))return null;
        var result=new List<IndustrialStudy>();
        foreach(var group in groups)
        {
            ct.ThrowIfCancellationRequested();
            var orders=group.Where(i=>i<n).Select(i=>d.Orders[i]).ToArray();
            var activities=group.Where(i=>i>=n).Select(i=>p.Activities[i-n]).ToArray();
            var useRows=activities.SelectMany(a=>a.Uses??[]).Select(u=>Keys.Resource(u.Resource,u.Day)).ToHashSet(StringComparer.Ordinal);
            var localBudgets=budgets.Where(b=>owner.TryGetValue(Keys.Budget(b.Id),out int i)&&Root(i)==Root(group[0])).ToArray();
            var localMetrics=metrics.Select(m=>m with{Rates=activities.ToDictionary(a=>a.Id,a=>m.Rates[a.Id],StringComparer.Ordinal)}).ToArray();
            var sub=d with{Orders=orders,Planning=new(activities,(p.Capacities??[]).Where(c=>useRows.Contains(Keys.Resource(c.Resource,c.Day))).ToArray(),
                localBudgets,localMetrics,p.LinkedCapacityProof),ErpOrigin=null,ScenarioOrigin=null};
            result.Add(IndustrialStudy.Read(StudyWire.Encode(sub)));
        }
        return result.ToArray();
    }

    internal static StudyVerdict Replay(IndustrialStudy study,StudyEvidence proof,CancellationToken ct)
    {
        Admission.Require(proof.Multipliers.Count==0&&proof.Branches is null&&proof.Components is {Length:>0 and <=256},"Invalid component certificate.");
        var parts=Discover(study.Data,ct)??throw new StudyException("Unsupported component partition.");
        var entries=proof.Components!;
        bool impossible=proof.Witness=="component-infeasibility";
        if(impossible)
        {
            Admission.Require(entries.Length==1&&proof.Decisions.Count==0,"Invalid component infeasibility coverage.");
            var e=entries[0];
            Admission.Require(e is not null&&e.Index>=0&&e.Index<parts.Length&&e.Evidence is not null&&e.Evidence.Components is null&&e.Evidence.Goal==proof.Goal,"Invalid component identity.");
            Admission.Require(StudyVerifier.Verify(parts[e!.Index],e.Evidence!,ct).Status=="ProvenInfeasible","Component does not prove infeasibility.");
            return new("ProvenInfeasible",ProofKind:"exact-component-composition",CheckedAssignments:1);
        }
        Admission.Require(entries.Length==parts.Length,"Incomplete component coverage.");
        var combined=new Dictionary<string,Q>(StringComparer.Ordinal);
        Q objective=0,bound=0;
        for(int i=0;i<parts.Length;i++)
        {
            ct.ThrowIfCancellationRequested();
            var e=entries[i];
            Admission.Require(e is not null&&e.Index==i&&e.Evidence is not null&&e.Evidence.Components is null&&e.Evidence.Goal==proof.Goal,"Invalid or reordered component.");
            var v=StudyVerifier.Verify(parts[i],e!.Evidence!,ct);
            Admission.Require(v.Status is "ProvenOptimal" or "CertifiedGap"&&v.Objective is not null&&v.LowerBound is not null,"Unproved component.");
            objective+=v.Objective!.Value;bound+=v.LowerBound!.Value;
            foreach(var (id,x) in e!.Evidence!.Decisions)Admission.Require(combined.TryAdd(id,x),"Duplicate component decision.");
        }
        Admission.Require(proof.Decisions.Count==combined.Count&&combined.All(x=>proof.Decisions.TryGetValue(x.Key,out var v)&&v==x.Value),"Original decisions differ from component union.");
        var original=StudyVerifier.Verify(study,proof with{Witness="plan",Components=null},ct);
        Admission.Require(original.Objective==objective&&bound<=objective,"Invalid aggregate objective or bound.");
        return original with{Status=bound==objective?"ProvenOptimal":"CertifiedGap",LowerBound=bound,AbsoluteGap=objective-bound,ProofKind="exact-component-composition",CheckedAssignments=parts.Length};
    }
}
