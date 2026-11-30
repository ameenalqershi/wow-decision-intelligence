using System.Text.Json.Serialization;
using WowDi.Research.Sparse;

namespace WowDi.IndustrialPlanning;

public sealed record ScenarioPatch(string Schema, string BaseSha256, string RevisionId, StudyChange[] Changes);

[JsonPolymorphic(TypeDiscriminatorPropertyName = "op")]
[JsonDerivedType(typeof(SetCapacity),"set-capacity")]
[JsonDerivedType(typeof(SetCost),"set-cost")]
[JsonDerivedType(typeof(SetDemand),"set-demand")]
[JsonDerivedType(typeof(RescheduleReceipt),"reschedule-receipt")]
[JsonDerivedType(typeof(SetBudget),"set-budget")]
[JsonDerivedType(typeof(SetMaximum),"set-maximum")]
[JsonDerivedType(typeof(AddCapacity),"add-capacity")]
[JsonDerivedType(typeof(AddActivity),"add-activity")]
[JsonDerivedType(typeof(ReplaceActivity),"replace-activity")]
[JsonDerivedType(typeof(ReplaceOrder),"replace-order")]
public abstract record StudyChange;
public sealed record SetCapacity(string Resource, DateOnly Day, Q Limit) : StudyChange;
public sealed record SetCost(string Activity, string Category, Q Rate) : StudyChange;
public sealed record SetDemand(string Order, Q Quantity) : StudyChange;
public sealed record RescheduleReceipt(string Activity, DateOnly Arrival) : StudyChange;
public sealed record SetBudget(string Budget, Q Limit) : StudyChange;
public sealed record SetMaximum(string Activity, Q Maximum) : StudyChange;
public sealed record AddCapacity(Capacity Capacity) : StudyChange;
public sealed record AddActivity(Activity Activity) : StudyChange;
public sealed record ReplaceActivity(Activity Activity) : StudyChange;
public sealed record ReplaceOrder(Order Order) : StudyChange;

public static class StudyScenarios
{
    public static byte[] Apply(IndustrialStudy baseline, ScenarioPatch patch, CancellationToken token = default)
    {
        var data = baseline.Data;
        Admission.Require(patch.Schema == "wowdi.industrial-scenario/1" && patch.BaseSha256 == baseline.SourceSha256 &&
            patch.RevisionId != data.RevisionId && patch.Changes is { Length: > 0 }, "Scenario requires the exact baseline and a new revision.");
        var orders = data.Orders.ToDictionary(o => o.Id);
        var activities = (data.Planning?.Activities ?? []).ToDictionary(a => a.Id);
        var capacities = (data.Planning?.Capacities ?? []).ToDictionary(c => (c.Resource,c.Day));
        var budgets = (data.Planning?.Budgets ?? []).ToDictionary(b => b.Id);
        static T Find<K,T>(Dictionary<K,T> map, K id) where K : notnull =>
            map.TryGetValue(id,out var value) ? value : throw new StudyException("Unknown scenario target: " + id);
        foreach (var change in patch.Changes)
        {
            token.ThrowIfCancellationRequested();
            if (change is not (SetDemand or ReplaceOrder) && data.Planning is null)
                throw new StudyException("This scenario needs a declared planning model.");
            if(data.Planning?.Metrics is {Length:>0}&&change is AddActivity or ReplaceActivity)throw new StudyException("Metric rates must be re-declared in a new source when activities change.");
            switch (change)
            {
                case SetCapacity c:
                    var key = (c.Resource,c.Day);
                    capacities[key] = Find(capacities,key) with { Limit=c.Limit };
                    break;
                case SetCost c:
                    var a = Find(activities,c.Activity);
                    Admission.Require(a.Costs is not null,"Declare the complete cost breakdown before changing a rate.");
                    var rates = new Dictionary<string,Q>(a.Costs!) { [c.Category]=c.Rate };
                    activities[c.Activity] = a with { Costs=rates };
                    break;
                case RescheduleReceipt c:
                    var buy = Find(activities,c.Activity);
                    Admission.Require(buy.Kind == "purchase","Only a purchase arrival may be rescheduled with this operation.");
                    activities[c.Activity] = buy with { Flows=[buy.Flows[0] with { Day=c.Arrival }] };
                    break;
                case SetDemand c: orders[c.Order] = Find(orders,c.Order) with { Quantity=c.Quantity }; break;
                case SetBudget c: budgets[c.Budget] = Find(budgets,c.Budget) with { Limit=c.Limit }; break;
                case SetMaximum c: activities[c.Activity] = Find(activities,c.Activity) with { Maximum=c.Maximum }; break;
                case AddCapacity c: Admission.Require(capacities.TryAdd((c.Capacity.Resource,c.Capacity.Day),c.Capacity),"Scenario repeats a capacity."); break;
                case AddActivity c: Admission.Require(activities.TryAdd(c.Activity.Id,c.Activity),"Scenario repeats an activity."); break;
                case ReplaceActivity c: Find(activities,c.Activity.Id); activities[c.Activity.Id]=c.Activity; break;
                case ReplaceOrder c: Find(orders,c.Order.Id); orders[c.Order.Id]=c.Order; break;
                default: throw new StudyException("Invalid scenario operation.");
            }
        }
        var plan = data.Planning is null ? null : new ProductionPlan(activities.Values.ToArray(),capacities.Values.ToArray(),budgets.Values.ToArray(),data.Planning.Metrics,data.Planning.LinkedCapacityProof,data.Planning.ReduceLinkedCapacity);
        var next = data with { RevisionId=patch.RevisionId, Orders=orders.Values.ToArray(), Planning=plan, ErpOrigin=null, ScenarioOrigin=new(baseline.SourceSha256,StudyWire.Hash(StudyWire.Encode(patch))) };
        Admission.Check(next);
        var bytes = StudyWire.Encode(next);
        Admission.Require(bytes.Length <= StudyWire.MaximumBytes,"Revised source exceeds 128 MiB.");
        return bytes;
    }
}
