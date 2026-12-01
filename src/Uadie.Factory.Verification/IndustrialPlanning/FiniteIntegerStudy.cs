using WowDi.Research.Sparse;

namespace WowDi.IndustrialPlanning;

// Declared finite all-integer profile; no relaxation or rounding. The
// independent checker enumerates source quantities, not compiled matrix rows.
internal static class FiniteIntegerStudy
{
    internal const int Limit=20000;
    internal static bool Admit(StudyData data)
    {
        var a=data.Planning?.Activities;
        if(a is not {Length:>0 and <=12}||data.Orders.Length>128||data.Orders.Any(o=>o.ShortfallPenalty is not null||o.EligibleLots is not null)||
            (data.Planning!.Capacities?.Length??0)>128||(data.Planning.Budgets?.Length??0)>32||(data.Planning.Metrics?.Length??0)>32||
            a.Any(v=>!v.Integer||v.Minimum<0||v.Maximum>1000000||v.Flows.Length>32||(v.Uses?.Length??0)>32||(v.Costs?.Count??0)>32))return false;
        long size=1;
        foreach(var v in a){long count=(long)(v.Maximum-v.Minimum).N+1;if(size>Limit/count)return false;size*=count;}
        return true;
    }
    // The source-side enumerator is independent of compiler matrices.
    internal static long EnumerateFeasible(StudyData d,Action<Q[],Q,Dictionary<string,Q>> visit,CancellationToken ct)
    {
        Admission.Require(Admit(d),"Finite integer domain unavailable.");
        var metrics=d.Planning!.Metrics??[];
        var a=d.Planning.Activities;var values=new Q[a.Length];long checkedAssignments=0;
        var demand=new Dictionary<string,Q>();
        static void Add(Dictionary<string,Q> target,string key,Q value)=>target[key]=target.GetValueOrDefault(key)+value;
        foreach(var o in d.Orders)Add(demand,Keys.Material(o),o.Quantity);
        void Enumerate(int j)
        {
            ct.ThrowIfCancellationRequested();
            if(j<a.Length)
            {
                for(Q x=a[j].Minimum;x<=a[j].Maximum;x+=1){values[j]=x;Enumerate(j+1);}
                return;
            }
            checkedAssignments++;
            var net=new Dictionary<string,Q>();var uses=new Dictionary<string,Q>();var budgetUse=new Dictionary<string,Q>();
            var impact=metrics.ToDictionary(m=>m.Id,_=>Q.Zero,StringComparer.Ordinal);Q cost=0;
            for(int i=0;i<a.Length;i++)
            {
                var item=a[i];Q x=values[i];
                foreach(var f in item.Flows)Add(net,Keys.Material(f),x*f.Amount);
                foreach(var u in item.Uses??[])Add(uses,Keys.Resource(u.Resource,u.Day),x*u.Amount);
                foreach(var m in metrics)Add(impact,m.Id,x*m.Rates[item.Id]);
                foreach(var (category,rate) in item.Costs??[])
                {
                    cost+=x*rate;
                    foreach(var b in d.Planning.Budgets??[])if(b.Covers(item.Day)&&b.Categories.Contains(category))Add(budgetUse,b.Id,x*rate);
                }
            }
            if(demand.Any(r=>net.GetValueOrDefault(r.Key)!=r.Value)||net.Any(r=>demand.GetValueOrDefault(r.Key)!=r.Value)||
                (d.Planning.Capacities??[]).Any(c=>uses.GetValueOrDefault(Keys.Resource(c.Resource,c.Day))>c.Limit)||
                (d.Planning.Budgets??[]).Any(b=>budgetUse.GetValueOrDefault(b.Id)>b.Limit)||
                metrics.Any(m=>m.Limit is {} cap&&impact.GetValueOrDefault(m.Id)>cap))return;
            visit(values,cost,impact);
        }
        Enumerate(0);return checkedAssignments;
    }

    internal static StudyVerdict Replay(IndustrialStudy study,StudyEvidence proof,CancellationToken ct)
    {
        var d=study.Data;
        Admission.Require(Admit(d)&&(proof.Goal is "min-cost" or "min-net-cost"||proof.Goal.StartsWith("min-metric:",StringComparison.Ordinal))&&proof.Multipliers.Count==0,"Finite integer proof profile unavailable.");
        bool infeasible=proof.Witness=="finite-infeasibility";
        Admission.Require(!infeasible||proof.Decisions.Count==0,"Finite infeasibility cannot contain decisions.");
        bool netCost=proof.Goal=="min-net-cost";
        string? metricId=proof.Goal.StartsWith("min-metric:",StringComparison.Ordinal)?proof.Goal["min-metric:".Length..]:null;
        Q offset=netCost?-d.Orders.Aggregate(Q.Zero,(sum,o)=>sum+o.Quantity*o.RevenuePerUnit!.Value):Q.Zero;
        Q? best=null;
        long checkedAssignments=EnumerateFeasible(d,(_,cash,impact)=>{
            Q cost=metricId is null?cash+offset:impact[metricId];
            if(best is null||cost<best.Value)best=cost;
        },ct);
        if(infeasible)
        {
            Admission.Require(best is null,"Finite domain contains a feasible plan.");
            return new("ProvenInfeasible",ProofKind:"finite-integer-enumeration",CheckedAssignments:checkedAssignments);
        }
        var result=StudyVerifier.Verify(study,proof with{Witness="plan"},ct);
        Admission.Require(best is not null&&result.Objective==best,"Finite integer optimum not independently established.");
        return result with{Status="ProvenOptimal",LowerBound=best,AbsoluteGap=Q.Zero,ProofKind="finite-integer-enumeration",CheckedAssignments=checkedAssignments};
    }
}
