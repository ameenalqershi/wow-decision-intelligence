using WowDi.Research.Sparse;

namespace WowDi.IndustrialPlanning;

internal static class Admission
{
    internal static void Require(bool valid, string reason)
    {
        if (!valid) throw new StudyException(reason);
    }

    internal static void Id(string? value, string field) =>
        Require(!string.IsNullOrWhiteSpace(value) && value.Length <= 160 && value.Trim() == value &&
            !value.Contains('|') && !value.Any(char.IsControl), "Invalid identifier in " + field + ".");

    internal static Readiness Check(StudyData data)
    {
        Require(data.Schema == StudyWire.Version, "Unsupported industrial schema version.");
        Id(data.TenantId, "tenantId"); Id(data.ModelId, "modelId"); Id(data.RevisionId, "revisionId");
        if (data.Currency is not null)
            Require(data.Currency.Length == 3 && data.Currency.All(c => c is >= 'A' and <= 'Z'), "Expected a three-letter currency code.");
        Require(data.Orders is { Length: > 0 }, "At least one order is required.");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var units = new Dictionary<string,string>(StringComparer.Ordinal);
        var days = new HashSet<DateOnly>();
        var demand = new Dictionary<(string Site, string Item, string Unit),Q>();
        void Item(string site, string item, string unit, DateOnly day)
        {
            Id(site,"site"); Id(item,"item"); Id(unit,"unit"); days.Add(day);
            Require(units.TryAdd(item,unit) || units[item] == unit, "Conflicting units for item " + item + ".");
        }
        foreach (var o in data.Orders)
        {
            if (o is null) throw new StudyException("Null order.");
            Id(o.Id,"order"); Require(ids.Add(o.Id), "Duplicate order " + o.Id + ".");
            Item(o.Site,o.Item,o.Unit,o.Day);
            Require(o.Quantity >= 0 && (o.MinimumDelivery ?? o.Quantity) >= 0 &&
                (o.MinimumDelivery ?? o.Quantity) <= o.Quantity && (o.ShortfallPenalty ?? 0) >= 0, "Invalid delivery terms for " + o.Id + ".");
            Require(o.MinimumDelivery is null || o.MinimumDelivery == o.Quantity || o.ShortfallPenalty is not null,
                "A soft delivery commitment requires an explicit shortfall penalty for " + o.Id + ".");
            var key = (o.Site,o.Item,o.Unit);
            demand[key] = demand.GetValueOrDefault(key) + o.Quantity;
        }
        var planNeeds = new List<string>();
        var costNeeds = new List<string>();
        if (data.Currency is null) costNeeds.Add("currency");
        var plan = data.Planning;
        if (plan is null) planNeeds.Add("planning");
        else
        {
            Require(plan.Activities is not null, "Expected planning.activities.");
            var caps = new Dictionary<(string,DateOnly),string>();
            var resourceUnits = new Dictionary<string,string>();
            foreach (var cap in plan.Capacities ?? [])
            {
                if (cap is null) throw new StudyException("Null capacity.");
                Id(cap.Resource,"resource"); Id(cap.Unit,"capacity.unit"); days.Add(cap.Day);
                Require(cap.Limit >= 0 && caps.TryAdd((cap.Resource,cap.Day), cap.Unit), "Invalid or duplicate capacity " + cap.Resource + ".");
                Require(resourceUnits.TryAdd(cap.Resource,cap.Unit) || resourceUnits[cap.Resource] == cap.Unit, "Conflicting resource units.");
            }
            ids.Clear();
            foreach (var b in plan.Budgets ?? [])
            {
                if (b is null) throw new StudyException("Null budget.");
                Id(b.Id,"budget");
                Require(ids.Add(b.Id) && b.Limit >= 0 && b.Categories is { Length: > 0 } &&
                    (b.From is null || b.Through is null || b.From <= b.Through), "Invalid budget " + b.Id + ".");
                var categories = new HashSet<string>();
                foreach (var category in b.Categories)
                { Id(category,"budget.category"); Require(categories.Add(category), "Duplicate budget category."); }
            }
            if (plan.Budgets is { Length: > 0 } && data.Currency is null) planNeeds.Add("currency");
            ids.Clear();
            foreach (var a in plan.Activities!)
            {
                if (a is null) throw new StudyException("Null activity.");
                Id(a.Id,"activity"); Require(ids.Add(a.Id), "Duplicate activity " + a.Id + ".");
                days.Add(a.Day);
                Require(a.Minimum >= 0 && a.Maximum >= a.Minimum && (!a.Integer || a.Minimum.IsInteger && a.Maximum.IsInteger),
                    "Invalid activity bounds for " + a.Id + ".");
                Require(a.Flows is not null, "Expected flows for " + a.Id + ".");
                foreach (var f in a.Flows!)
                {
                    if (f is null) throw new StudyException("Null flow.");
                    Item(f.Site,f.Item,f.Unit,f.Day);
                    Require(f.Amount != 0 && f.Day >= a.Day, "Invalid material date or zero flow for " + a.Id + ".");
                }
                foreach (var u in a.Uses ?? [])
                {
                    if (u is null) throw new StudyException("Null resource use.");
                    Require(u.Resource is not null && u.Day >= a.Day && u.Amount > 0 &&
                        caps.TryGetValue((u.Resource,u.Day), out var unit) && unit == u.Unit, "Missing capacity or invalid resource use on " + a.Id + ".");
                }
                if (a.Costs is null && a.Maximum > 0)
                {
                    string field = "activities[" + a.Id + "].costs";
                    costNeeds.Add(field);
                    if ((plan.Budgets ?? []).Any(b => b.Covers(a.Day))) planNeeds.Add(field);
                }
                foreach (var (category, amount) in a.Costs ?? [])
                { Id(category,"cost category"); Require(amount >= 0, "Negative cost on " + a.Id + "."); }
                CheckKind(a);
            }
        }
        var totals = demand.OrderBy(p => p.Key.Site,StringComparer.Ordinal).ThenBy(p => p.Key.Item,StringComparer.Ordinal)
            .Select(p => new DemandTotal(p.Key.Site,p.Key.Item,p.Key.Unit,p.Value)).ToArray();
        return new(planNeeds.Count == 0, planNeeds.Count == 0 && costNeeds.Count == 0,
            planNeeds.Distinct().ToArray(), planNeeds.Concat(costNeeds).Distinct().ToArray(), totals,
            data.Orders.Length, plan?.Activities.Length ?? 0, days.Count);
    }

    private static void CheckKind(Activity a)
    {
        var f = a.Flows;
        bool valid = a.Kind switch
        {
            "purchase" => f.Length == 1 && f[0].Amount > 0,
            "opening" => f.Length == 1 && f[0].Amount > 0 && a.Minimum == a.Maximum && f[0].Day == a.Day,
            "closing" or "disposal" => f.Length == 1 && f[0].Amount < 0 && f[0].Day == a.Day,
            "production" => f.Any(p => p.Amount > 0) && f.Where(p => p.Amount < 0).All(p => p.Day == a.Day) &&
                f.All(p => p.Site == f[0].Site),
            "maintenance" => f.Length == 0 && a.Uses is { Length: > 0 },
            "carry" or "transfer" => ValidMovement(a),
            _ => false
        };
        Require(valid, "Unsupported or inconsistent " + a.Kind + " activity " + a.Id + ".");
    }

    private static bool ValidMovement(Activity a)
    {
        if (a.Flows.Length != 2) return false;
        var from = a.Flows[0]; var to = a.Flows[1];
        if (from.Amount > 0) (from,to) = (to,from);
        return from.Amount < 0 && from.Amount == -to.Amount && from.Item == to.Item && from.Unit == to.Unit &&
            from.Day == a.Day && to.Day >= from.Day &&
            (a.Kind == "carry" ? to.Site == from.Site && to.Day > from.Day : to.Site != from.Site);
    }
}
