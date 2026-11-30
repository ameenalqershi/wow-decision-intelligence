using WowDi.Research.Sparse;
namespace WowDi.IndustrialPlanning;

public sealed record ExecutedFlow(string Item,string Unit,string Site,DateOnly Day,Q Quantity,string? Lot=null);
public sealed record ExecutedUse(string Resource,string Unit,DateOnly Day,Q Quantity);
public sealed record ExecutedActivity(string Id,string Kind,DateOnly Day,Q Quantity,ExecutedFlow[] Flows,ExecutedUse[] Uses,Dictionary<string,Q>? Cost);
public sealed record OrderDelivery(string Id,string Item,string Unit,string Site,DateOnly Day,Q Requested,Q Delivered,Q Shortfall,Q? Penalty,Q? Revenue=null,string? Lot=null);
public sealed record ResourceBalance(string Resource,string Unit,DateOnly Day,Q Limit,Q Used,Q Remaining);
public sealed record BudgetBalance(string Id,Q Limit,Q Used,Q Remaining);
public sealed record IndustrialReport(string TenantId,string ModelId,string RevisionId,string SourceSha256,string? Currency,
    StudyVerdict Verdict,ExecutedActivity[]? Activities,OrderDelivery[]? Orders,Dictionary<string,Q>? InfeasibilityMultipliers,
    ResourceBalance[]? Resources=null,BudgetBalance[]? Budgets=null,Q? RelativeGap=null,MaterialLot[]? Lots=null,LotTraceReport? Trace=null);
public static class StudyReport
{
    public static IndustrialReport Build(IndustrialStudy study,StudyEvidence proof,CancellationToken ct=default)
    {
        var verdict=StudyVerifier.Verify(study,proof,ct);
        var d=study.Data;
        if(verdict.Status=="ProvenInfeasible")
            return new(d.TenantId,d.ModelId,d.RevisionId,study.SourceSha256,d.Currency,verdict,null,null,new(proof.Multipliers));
        var activities=new List<ExecutedActivity>();
        foreach(var a in d.Planning!.Activities)
        {
            ct.ThrowIfCancellationRequested();
            Q x=proof.Decisions.GetValueOrDefault(Keys.Activity(a.Id));
            activities.Add(new(a.Id,a.Kind,a.Day,x,a.Flows.Select(f=>new ExecutedFlow(f.Item,f.Unit,f.Site,f.Day,x*f.Amount,f.Lot)).ToArray(),
                (a.Uses??[]).Select(u=>new ExecutedUse(u.Resource,u.Unit,u.Day,x*u.Amount)).ToArray(),
                a.Costs?.ToDictionary(c=>c.Key,c=>c.Value*x,StringComparer.Ordinal)));
        }
        var orders=d.Orders.Select(o=>{
            Q delivered=verdict.Delivered![o.Id],shortfall=o.Quantity-delivered;
            return new OrderDelivery(o.Id,o.Item,o.Unit,o.Site,o.Day,o.Quantity,delivered,shortfall,o.ShortfallPenalty is {} p?p*shortfall:null,o.RevenuePerUnit is {} r?r*delivered:null,o.Lot);
        }).ToArray();
        var resources=(d.Planning.Capacities??[]).Select(c=>{
            Q used=verdict.ResourceUse!.GetValueOrDefault(Keys.Resource(c.Resource,c.Day));
            return new ResourceBalance(c.Resource,c.Unit,c.Day,c.Limit,used,c.Limit-used);
        }).ToArray();
        var budgets=new List<BudgetBalance>();
        foreach(var b in d.Planning.Budgets??[])
        {
            ct.ThrowIfCancellationRequested();
            var categories=b.Categories.ToHashSet(StringComparer.Ordinal);
            Q used=0;
            foreach(var a in activities)
                if(b.Covers(a.Day)&&a.Cost is not null)
                    foreach(var (category,amount) in a.Cost)
                        if(categories.Contains(category))used+=amount;
            if(categories.Contains("shortfall"))
                foreach(var o in orders)if(b.Covers(o.Day))used+=o.Penalty??0;
            budgets.Add(new(b.Id,b.Limit,used,b.Limit-used));
        }
        Q? gap=verdict.Objective is {} objective&&verdict.AbsoluteGap is {} absolute
            ?objective==0?(absolute==0?Q.Zero:null):absolute/(objective<0?-objective:objective):null;
        return new(d.TenantId,d.ModelId,d.RevisionId,study.SourceSha256,d.Currency,verdict,activities.ToArray(),orders,null,resources,budgets.ToArray(),gap,d.Lots,d.TraceLots==true?LotTrace.Build(d,proof,verdict,ct):null);
    }
}
