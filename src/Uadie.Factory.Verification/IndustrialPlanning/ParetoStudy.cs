using WowDi.Research.Sparse;
namespace WowDi.IndustrialPlanning;

public sealed record ParetoSource(string Schema,StudyData Model,string[] Objectives);
public sealed record ParetoPoint(Q[] Values,Dictionary<string,Q> Decisions);
public sealed record ParetoProof(string Schema,string SourceSha256,ParetoPoint[] Points);
public sealed record ParetoVerdict(string Status,string[] Objectives,string[] Units,ParetoPoint[] Points,long CheckedAssignments,int FeasibleVectors);
public sealed record ParetoRun(string Status,ParetoProof? Evidence=null,ParetoVerdict? Verdict=null,string? Reason=null);
public sealed class ParetoModel
{
    public const int MaximumBytes=1048576;
    public const int MaximumAssignments=4096;
    public const int MaximumPoints=256;
    private readonly byte[] raw;
    public string Hash{get;}
    public ParetoSource Source=>StudyWire.Decode<ParetoSource>(raw);
    private ParetoModel(byte[] bytes){raw=bytes;Hash=StudyWire.Hash(bytes);}
    public static ParetoModel Read(byte[] bytes)
    {
        Admission.Require(bytes.Length is >0 and <=MaximumBytes,"Pareto source size.");
        var raw=bytes.ToArray();var s=StudyWire.Decode<ParetoSource>(raw);
        Admission.Require(s.Schema=="wowdi.industrial-pareto/1"&&s.Model is not null&&s.Objectives is {Length:>=2 and <=4}&&
            s.Objectives.Distinct(StringComparer.Ordinal).Count()==s.Objectives.Length,"Invalid Pareto source.");
        var study=IndustrialStudy.Read(StudyWire.Encode(s.Model));
        var d=study.Data;
        if(!study.Readiness.CanOptimizeCost||!FiniteIntegerStudy.Admit(d)||d.ErpOrigin is not null||d.ScenarioOrigin is not null)
            throw new NotSupportedException("Pareto requires a bounded all-integer finite domain and declared costs.");
        long size=1;
        foreach(var a in d.Planning!.Activities)size*=((long)(a.Maximum-a.Minimum).N+1);
        if(size>MaximumAssignments)throw new NotSupportedException("Pareto assignment budget.");
        foreach(var goal in s.Objectives)
        {
            if(goal=="min-cost")continue;
            if(goal=="min-net-cost"){Admission.Require(d.Orders.All(o=>o.RevenuePerUnit is not null),"Missing revenue.");continue;}
            Admission.Require(goal is not null&&goal.StartsWith("min-metric:",StringComparison.Ordinal)&&
                (d.Planning.Metrics??[]).Any(m=>m.Id==goal["min-metric:".Length..]),"Unknown Pareto objective.");
        }
        return new(raw);
    }
    internal static string[] Units(ParetoSource s)=>s.Objectives.Select(g=>g.StartsWith("min-metric:",StringComparison.Ordinal)?
        s.Model.Planning!.Metrics!.Single(m=>m.Id==g["min-metric:".Length..]).Unit:s.Model.Currency!).ToArray();
    internal static string Key(Q[] x)=>string.Join("|",x.Select(q=>q.ToString()));
}

public static class ParetoVerifier
{
    public static ParetoVerdict Replay(ParetoModel model,ParetoProof proof,CancellationToken ct=default)
    {
        ct.ThrowIfCancellationRequested();
        var s=model.Source;var d=s.Model;var study=IndustrialStudy.Read(StudyWire.Encode(d));
        Admission.Require(proof.Schema=="wowdi.industrial-pareto-proof/1"&&proof.SourceSha256==model.Hash&&
            proof.Points is {Length:<=ParetoModel.MaximumPoints},"Pareto evidence scope.");
        Q revenue=s.Objectives.Contains("min-net-cost")?d.Orders.Aggregate(Q.Zero,(sum,o)=>sum+o.Quantity*o.RevenuePerUnit!.Value):Q.Zero;
        var attainable=new Dictionary<string,Q[]>(StringComparer.Ordinal);
        long checkedAssignments=FiniteIntegerStudy.EnumerateFeasible(d,(_,cash,impact)=>{
            var v=s.Objectives.Select(g=>g=="min-cost"?cash:g=="min-net-cost"?cash-revenue:impact[g["min-metric:".Length..]]).ToArray();
            attainable.TryAdd(ParetoModel.Key(v),v);
        },ct);
        // Independent completeness check: compare every distinct attainable
        // vector against every other, rather than trusting producer pruning.
        var frontier=new HashSet<string>(StringComparer.Ordinal);
        foreach(var (key,v) in attainable)
        {
            ct.ThrowIfCancellationRequested();
            bool dominated=false;
            foreach(var u in attainable.Values)
            {
                ct.ThrowIfCancellationRequested();
                bool all=true,strict=false;
                for(int k=0;k<v.Length;k++)
                {if(u[k]>v[k]){all=false;break;}if(u[k]<v[k])strict=true;}
                if(all&&strict){dominated=true;break;}
            }
            if(!dominated)frontier.Add(key);
        }
        Admission.Require(frontier.Count==proof.Points!.Length,"Incomplete or excessive Pareto frontier.");
        foreach(var point in proof.Points)
        {
            ct.ThrowIfCancellationRequested();
            Admission.Require(point is not null&&point.Values is not null&&point.Values.Length==s.Objectives.Length&&point.Decisions is not null,"Invalid Pareto point.");
            Admission.Require(frontier.Remove(ParetoModel.Key(point!.Values!)),"Duplicate or dominated Pareto vector.");
            for(int k=0;k<s.Objectives.Length;k++)
            {
                var v=StudyVerifier.Verify(study,StudyVerifier.Evidence(study,s.Objectives[k],"plan",point.Decisions!,[]),ct);
                Admission.Require(v.Objective==point.Values![k],"Incorrect Pareto witness objective.");
            }
        }
        Admission.Require(frontier.Count==0,"Missing Pareto vector.");
        return new(attainable.Count==0?"ProvenInfeasible":"ProvenCompleteFrontier",s.Objectives,ParetoModel.Units(s),proof.Points,checkedAssignments,attainable.Count);
    }
}
