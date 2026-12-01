using WowDi.Research.Sparse;

namespace WowDi.IndustrialPlanning;

public sealed record StudyEvidence(string Schema, string SourceSha256, string TenantId, string ModelId,
    string RevisionId, string Goal, string Witness, Dictionary<string,Q> Decisions, Dictionary<string,Q> Multipliers, IndustrialBranchNode[]? Branches=null,StudyComponentProof[]? Components=null);
public sealed record StudyVerdict(string Status, Q? Objective=null, Q? LowerBound=null, Q? AbsoluteGap=null,
    Dictionary<string,Q>? SpendByCategory=null, Dictionary<string,Q>? ResourceUse=null, Dictionary<string,Q>? Delivered=null,
    Q? CashSpend = null, Q? ShortfallPenalty = null, Q? ContradictionMargin = null,string? ProofKind=null,long? CheckedAssignments=null,Q? Revenue=null,Q? Profit=null,Dictionary<string,Q>? MetricTotals=null,string? ObjectiveUnit=null);

public static class StudyVerifier
{
    public const string EvidenceVersion = "wowdi.industrial-evidence/1";
    internal static StudyEvidence Evidence(IndustrialStudy study, string goal, string witness,
        Dictionary<string,Q> decisions, Dictionary<string,Q> dual) =>
        new(EvidenceVersion, study.SourceSha256, study.Data.TenantId, study.Data.ModelId, study.Data.RevisionId,
            goal, witness, decisions, dual);

    public static StudyVerdict Verify(IndustrialStudy study, StudyEvidence evidence, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var result = VerifyCore(study,evidence,token,false);
        token.ThrowIfCancellationRequested();
        return result;
    }

    internal static StudyVerdict VerifyCore(IndustrialStudy study,StudyEvidence evidence,CancellationToken token,bool boundOnly)
    {
        token.ThrowIfCancellationRequested();
        var data = study.Data;
        if(evidence.Decisions is null||evidence.Multipliers is null)throw new StudyException("Missing proof maps.");
        Admission.Require(evidence.Schema == EvidenceVersion && evidence.SourceSha256 == study.SourceSha256 &&
            evidence.TenantId == data.TenantId && evidence.ModelId == data.ModelId && evidence.RevisionId == data.RevisionId,
            "Evidence does not belong to this source and revision.");
        bool fefo=evidence.Goal=="min-fefo";
        if(fefo) Admission.Require(data.TraceLots==true && (data.FefoScoring is not null || data.Orders.Select(o=>o.Unit).Distinct(StringComparer.Ordinal).Count()==1) && data.Orders.All(o=>(o.EligibleLots is not null || o.Lot is not null) && (o.MinimumDelivery??o.Quantity)==o.Quantity && (o.ShortfallPenalty is null || o.MinimumDelivery==o.Quantity)) && evidence.Witness is "plan" or "infeasibility","Unsupported FEFO profile.");
        var expiry=fefo?data.Lots!.ToDictionary(l=>l.Id,l=>l.ExpiresOn):null;
        Q fefoTotal=0;
        bool netCost=evidence.Goal=="min-net-cost";
        string? metricId=evidence.Goal.StartsWith("min-metric:",StringComparison.Ordinal)?evidence.Goal["min-metric:".Length..]:null;
        var metrics=data.Planning?.Metrics??[];
        Admission.Require(metricId is null||metrics.Any(m=>m.Id==metricId),"Unknown impact metric.");
        bool minimize = evidence.Goal == "min-cost" || netCost || metricId is not null || fefo;
        Admission.Require(!netCost||data.Orders.All(o=>o.RevenuePerUnit is not null),"Missing order revenue.");
        Admission.Require((!netCost&&metrics.Length==0)||evidence.Witness is "plan" or "infeasibility" or "branch-plan" or "branch-infeasibility" or "finite-plan" or "finite-infeasibility" or "component-plan" or "component-infeasibility","Specialized proof profile unsupported for this objective or metrics.");
        Admission.Require(minimize ? study.Readiness.CanOptimizeCost : evidence.Goal == "feasibility" && study.Readiness.CanPlan,
            "Goal unavailable for this source.");
        if(evidence.Witness is "component-plan" or "component-infeasibility")
        {
            Admission.Require(minimize&&!boundOnly,"Component proof requires an optimization goal.");
            return StudyComponents.Replay(study,evidence,token);
        }
        Admission.Require(evidence.Components is null,"Unexpected component payload.");
        if(evidence.Witness is "branch-plan" or "branch-infeasibility")return IndustrialBranchVerifier.Replay(study,evidence,token);
        Admission.Require(evidence.Branches is null,"Unexpected branch payload.");
        if(evidence.Witness is "linked-capacity-plan" or "linked-capacity-infeasibility")return LinkedCapacityProfile.Replay(study,evidence,token);
        if(evidence.Witness is "finite-plan" or "finite-infeasibility")return FiniteIntegerStudy.Replay(study,evidence,token);
        bool exclusion = evidence.Witness == "infeasibility";
        Admission.Require(evidence.Witness == "plan" || exclusion && evidence.Decisions.Count == 0, "Invalid witness type or payload.");
        var multipliers = evidence.Multipliers;
        var seenRows = new HashSet<string>(StringComparer.Ordinal);
        var seenDecisions = new HashSet<string>(StringComparer.Ordinal);
        Q Price(string row)
        {
            seenRows.Add(row);
            return multipliers.GetValueOrDefault(row);
        }
        Q Choice(string name, Q lo, Q hi, bool integer)
        {
            seenDecisions.Add(name);
            Q x = evidence.Decisions.GetValueOrDefault(name);
            if (!exclusion&&!boundOnly)
                Admission.Require(x >= lo && x <= hi && (!integer || x.IsInteger), "Decision violates bounds or integrality: " + name);
            return x;
        }
        var budgets = data.Planning!.Budgets ?? [];
        var net = new Dictionary<string,Q>();
        var need = new Dictionary<string,Q>();
        var resourceUse = new Dictionary<string,Q>();
        var budgetUse = new Dictionary<string,Q>();
        var spend = new Dictionary<string,Q>();
        var delivered = new Dictionary<string,Q>();
        var metricTotals=metrics.ToDictionary(m=>m.Id,_=>Q.Zero,StringComparer.Ordinal);
        Q lower = 0, total = 0, revenue=0;
        static void Add(Dictionary<string,Q> target, string id, Q amount) => target[id] = target.GetValueOrDefault(id) + amount;
        void Box(Q reduced, Q lo, Q hi) => lower += reduced * (reduced.Sign >= 0 ? lo : hi);
        Q Account(string category, Q price, DateOnly day, Q quantity)
        {
            Add(spend,category,price * quantity);
            Q budgetDual = 0;
            foreach (var budget in budgets)
            {
                if (!budget.Covers(day) || !budget.Categories.Contains(category,StringComparer.Ordinal)) continue;
                string row = Keys.Budget(budget.Id);
                Add(budgetUse,row,price * quantity);
                budgetDual += Price(row) * price;
            }
            return budgetDual;
        }

        foreach (var o in data.Orders)
        {
            token.ThrowIfCancellationRequested();
            string row = o.EligibleLots is null?Keys.Material(o):Keys.OrderRow(o.Id);
            Q y = Price(row);
            lower += y * o.Quantity;
            Add(need,row,o.Quantity);
            if(netCost&&!exclusion)lower-=o.Quantity*o.RevenuePerUnit!.Value;
            Q weight=fefo ? (o.FefoPriority??Q.One)*(data.FefoScoring?.UnitWeights[o.Unit]??Q.One) : Q.Zero;
            if(fefo&&o.Lot is {} fixedLot&&!exclusion)
            {
                Q constant=weight*o.Quantity*Q.Of(expiry![fixedLot].DayNumber-o.Day.DayNumber);
                fefoTotal+=constant;lower+=constant;
            }
            if(o.EligibleLots is {} eligible)foreach(var lot in eligible)
            {
                string lotRow=Keys.LotRow(o,lot);
                Q x=Choice(Keys.Allocation(o.Id,lot),0,o.Quantity,false);
                Add(net,row,x);Add(net,lotRow,-x);
                Q preference=fefo ? weight*Q.Of(expiry![lot].DayNumber-o.Day.DayNumber) : Q.Zero;
                fefoTotal+=preference*x;
                Box(Price(lotRow)-y+(exclusion?Q.Zero:preference),0,o.Quantity);
            }
            Q shortage = 0;
            if (o.ShortfallPenalty is Q penalty)
            {
                Q allowed = o.Quantity - (o.MinimumDelivery ?? 0);
                shortage = Choice(Keys.Short(o.Id),0,allowed,false);
                Q budgetDual = Account("shortfall",penalty,o.Day,shortage);
                Box((minimize && !exclusion && !fefo && metricId is null ? penalty+(netCost?o.RevenuePerUnit!.Value:Q.Zero) : Q.Zero) - y - budgetDual,0,allowed);
                total += penalty * shortage;
                Add(net,row,shortage);
            }
            delivered.Add(o.Id,o.Quantity - shortage);
            if(netCost)revenue+=(o.Quantity-shortage)*o.RevenuePerUnit!.Value;
        }
        foreach (var a in data.Planning.Activities)
        {
            token.ThrowIfCancellationRequested();
            Q x = Choice(Keys.Activity(a.Id),a.Minimum,a.Maximum,a.Integer);
            Q weighted = 0, cost = 0;
            foreach (var f in a.Flows)
            {
                token.ThrowIfCancellationRequested();
                string row = Keys.Material(f);
                Add(net,row,x * f.Amount);
                weighted += Price(row) * f.Amount;
            }
            foreach (var u in a.Uses ?? [])
            {
                token.ThrowIfCancellationRequested();
                string row = Keys.Resource(u.Resource,u.Day);
                Add(resourceUse,row,x * u.Amount);
                weighted += Price(row) * u.Amount;
            }
            if (a.Costs is not null)
                foreach (var (category,rate) in a.Costs)
                {
                    cost += rate;
                    weighted += Account(category,rate,a.Day,x);
                }
            total += x * cost;
            foreach(var metric in metrics)
            {
                Q rate=metric.Rates[a.Id];
                metricTotals[metric.Id]+=rate*x;
                if(metric.Limit is not null)weighted+=Price(Keys.Metric(metric.Id))*rate;
                if(metric.Id==metricId)cost=rate;
            }
            Box((minimize && !exclusion && !fefo ? cost : Q.Zero) - weighted,a.Minimum,a.Maximum);
        }
        void Limit(string row, Q limit, Q usage)
        {
            token.ThrowIfCancellationRequested();
            Q y = Price(row);
            Admission.Require(y <= 0, "A capacity or budget multiplier has the wrong sign: " + row);
            lower += y * limit;
            if (!exclusion) Admission.Require(usage <= limit, "Capacity or budget exceeded: " + row);
        }
        foreach (var cap in data.Planning.Capacities ?? [])
        {
            string row = Keys.Resource(cap.Resource,cap.Day);
            Limit(row,cap.Limit,resourceUse.GetValueOrDefault(row));
        }
        foreach (var b in budgets)
        {
            string row = Keys.Budget(b.Id);
            Limit(row,b.Limit,budgetUse.GetValueOrDefault(row));
        }
        foreach(var metric in metrics)if(metric.Limit is {} limit)Limit(Keys.Metric(metric.Id),limit,metricTotals[metric.Id]);
        Admission.Require(evidence.Decisions.Keys.All(seenDecisions.Contains) && multipliers.Keys.All(seenRows.Contains),
            "Unknown decision or multiplier.");
        token.ThrowIfCancellationRequested();
        if (exclusion)
        {
            Admission.Require(lower > 0, "Infeasibility witness does not establish a contradiction.");
            return new("ProvenInfeasible",null,null,null,null,null,null,ContradictionMargin:lower);
        }
        if(boundOnly)return new("BoundOnly",LowerBound:lower);
        foreach (var (row,value) in need)
            Admission.Require(net.GetValueOrDefault(row) == value, "Unbalanced order material: " + row);
        foreach (var (row,value) in net)
            Admission.Require(value == need.GetValueOrDefault(row), "Unbalanced material: " + row);
        Q penalties=spend.GetValueOrDefault("shortfall");
        // Reserve shortfall for order penalties; real activity expenses cannot use that category.
        if (!minimize)
            return new("VerifiedFeasible",null,null,null,study.Readiness.CanOptimizeCost ? spend : null,resourceUse,delivered,
                study.Readiness.CanOptimizeCost ? total-penalties : null,penalties,MetricTotals:metrics.Length==0?null:metricTotals);
        Q objective=fefo?fefoTotal:metricId is null?total-revenue:metricTotals[metricId];
        Admission.Require(lower <= objective, "Bound exceeds verified objective.");
        return new(lower == objective ? "ProvenOptimal" : "CertifiedGap", objective, lower, objective - lower, spend,resourceUse,delivered,total-penalties,penalties,Revenue:netCost?revenue:null,Profit:netCost?-objective:null,MetricTotals:metrics.Length==0?null:metricTotals,ObjectiveUnit:fefo?(data.FefoScoring is not null?"score-days":data.Orders.Any(o=>o.FefoPriority is not null)?"priority-unit-days":"unit-days"):metricId is null?null:metrics.Single(m=>m.Id==metricId).Unit);
    }
}

public sealed record StudyComparison(StudyVerdict Baseline, StudyVerdict Revised, Q? ObjectiveDelta,
    Dictionary<string,Q>? SpendDelta, Dictionary<string,Q>? ResourceUseDelta, Dictionary<string,Q>? DeliveryDelta)
{
    public static StudyComparison Compare(IndustrialStudy first, StudyEvidence firstEvidence, IndustrialStudy second,
        StudyEvidence secondEvidence, CancellationToken token = default)
    {
        var a = first.Data; var b = second.Data;
        Admission.Require(a.TenantId == b.TenantId && a.ModelId == b.ModelId && a.Currency == b.Currency &&
            a.RevisionId != b.RevisionId && firstEvidence.Goal == secondEvidence.Goal, "Incompatible scenario identity, goal or currency.");
        if(firstEvidence.Goal=="min-fefo")
        {
            var x=a.FefoScoring;var y=b.FefoScoring;
            Admission.Require(x is null&&y is null||x is not null&&y is not null&&x.Source==y.Source&&
                x.UnitWeights.Count==y.UnitWeights.Count&&x.UnitWeights.All(kv=>y.UnitWeights.TryGetValue(kv.Key,out var weight)&&weight==kv.Value),
                "FEFO scoring policy changed between scenarios.");
            Admission.Require(x is not null||a.Orders.Select(o=>o.Unit).ToHashSet(StringComparer.Ordinal).SetEquals(b.Orders.Select(o=>o.Unit)),
                "FEFO quantity units changed between scenarios.");
            var original=a.Orders.ToDictionary(o=>o.Id);
            Admission.Require(b.Orders.All(o=>!original.TryGetValue(o.Id,out var old)||(old.FefoPriority??Q.One)==(o.FefoPriority??Q.One)),
                "FEFO priority changed between scenarios.");
        }
        var left = StudyVerifier.Verify(first,firstEvidence,token);
        var right = StudyVerifier.Verify(second,secondEvidence,token);
        // A reused ID must still refer to a comparable physical quantity.
        var orders = a.Orders.ToDictionary(o => o.Id);
        foreach (var o in b.Orders)
            if (orders.TryGetValue(o.Id,out var old))
                Admission.Require((old.Item,old.Unit,old.Site) == (o.Item,o.Unit,o.Site), "Changed identity of order " + o.Id);
        var units = (a.Planning?.Capacities ?? []).DistinctBy(c => c.Resource).ToDictionary(c => c.Resource,c => c.Unit);
        foreach (var c in b.Planning?.Capacities ?? [])
            Admission.Require(!units.TryGetValue(c.Resource,out var unit) || c.Unit == unit, "Changed unit for " + c.Resource);
        return new(left,right,right.Objective - left.Objective, Delta(left.SpendByCategory,right.SpendByCategory),
            Delta(left.ResourceUse,right.ResourceUse),Delta(left.Delivered,right.Delivered));
    }
    private static Dictionary<string,Q>? Delta(Dictionary<string,Q>? left, Dictionary<string,Q>? right)
    {
        if (left is null || right is null) return null;
        return left.Keys.Union(right.Keys,StringComparer.Ordinal).ToDictionary(key => key,
            key => right.GetValueOrDefault(key) - left.GetValueOrDefault(key),StringComparer.Ordinal);
    }
}
