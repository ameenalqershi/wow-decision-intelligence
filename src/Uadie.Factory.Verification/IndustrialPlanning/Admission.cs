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
        Require(data.ErpOrigin is null || data.ScenarioOrigin is null,"Ambiguous source lineage.");
        if (data.ErpOrigin is {} erp) ValidateErpOrigin(erp, data.Currency, "wowdi.industrial-erp/import-2", "wowdi.industrial-erp/import-3");
        if(data.ScenarioOrigin is {} scenario)
            Require(Digest(scenario.BaseSha256)&&Digest(scenario.PatchSemanticSha256),"Invalid scenario lineage.");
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
        var lots=new Dictionary<string,MaterialLot>(StringComparer.Ordinal);
        var tracked=new HashSet<string>(StringComparer.Ordinal);
        Require((data.Lots?.Length??0)<=100000,"Too many lots.");
        bool explicitQuality=(data.Lots??[]).Any(l=>l?.QualityStatus is not null);
        foreach(var lot in data.Lots??[])
        {
            if(lot is null)throw new StudyException("Null material lot.");
            Id(lot.Id,"lot");Id(lot.Item,"lot.item");Id(lot.Unit,"lot.unit");
            Require((!explicitQuality||lot.QualityStatus is not null)&&lot.QualityStatus is null or "released" or "quarantined" or "rejected","Invalid or incomplete lot quality status.");
            Require(lot.AvailableFrom<=lot.ExpiresOn&&lots.TryAdd(lot.Id,lot),"Invalid or duplicate lot.");
            Require(units.TryAdd(lot.Item,lot.Unit)||units[lot.Item]==lot.Unit,"Conflicting lot units.");
            tracked.Add(lot.Item);
        }
        foreach (var o in data.Orders)
        {
            if (o is null) throw new StudyException("Null order.");
            Id(o.Id,"order"); Require(ids.Add(o.Id), "Duplicate order " + o.Id + ".");
            Item(o.Site,o.Item,o.Unit,o.Day);
            if(o.EligibleLots is {} eligible)
            {
                Require(data.TraceLots==true&&o.Lot is null&&eligible.Length is >0 and <=2048&&eligible.Distinct(StringComparer.Ordinal).Count()==eligible.Length,"Invalid or duplicate eligible lots.");
                foreach(var id in eligible)Require(id is not null&&lots.TryGetValue(id,out var lot)&&lot.Item==o.Item&&lot.Unit==o.Unit&&(lot.QualityStatus is null or "released")&&o.Day>=lot.AvailableFrom&&o.Day<=lot.ExpiresOn,"Invalid eligible order lot or expiry.");
            }
            if(o.Lot is {} orderLot)Require(data.TraceLots==true&&lots.TryGetValue(orderLot,out var l)&&l.Item==o.Item&&l.Unit==o.Unit&&(l.QualityStatus is null or "released")&&o.Day>=l.AvailableFrom&&o.Day<=l.ExpiresOn,"Invalid order lot or expiry.");
            Require(o.FefoPriority is null || o.FefoPriority > 0,"FEFO priority must be positive.");
            Require(o.RevenuePerUnit is null || o.RevenuePerUnit >= 0,"Negative order revenue.");
            Require(o.Quantity >= 0 && (o.MinimumDelivery ?? o.Quantity) >= 0 &&
                (o.MinimumDelivery ?? o.Quantity) <= o.Quantity && (o.ShortfallPenalty ?? 0) >= 0, "Invalid delivery terms for " + o.Id + ".");
            Require(o.MinimumDelivery is null || o.MinimumDelivery == o.Quantity || o.ShortfallPenalty is not null,
                "A soft delivery commitment requires an explicit shortfall penalty for " + o.Id + ".");
            var key = (o.Site,o.Item,o.Unit);
            demand[key] = demand.GetValueOrDefault(key) + o.Quantity;
        }
        if(data.FefoScoring is {} scoring)
        {
            Require(!string.IsNullOrWhiteSpace(scoring.Source)&&scoring.Source.Length<=512&&!scoring.Source.Any(char.IsControl),"Invalid FEFO scoring authority.");
            Require(scoring.UnitWeights is not null&&scoring.UnitWeights.Count<=2048&&scoring.UnitWeights.Count>0&&scoring.UnitWeights.Values.All(w=>w>0),"Invalid FEFO scoring weights.");
            Require(scoring.UnitWeights!.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(data.Orders.Select(o=>o.Unit)),"FEFO scoring must cover exactly the canonical order units.");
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
                    if(f.Lot is {} lotId)
                    {
                        Require(lots.TryGetValue(lotId,out var lot)&&lot.Item==f.Item&&lot.Unit==f.Unit&&
                            (a.Kind!="production"||f.Amount>0||lot.QualityStatus is null or "released")&&f.Day>=lot.AvailableFrom&&f.Day<=lot.ExpiresOn,"Unknown, mismatched or expired material lot on "+a.Id+".");
                    }
                    else if(tracked.Contains(f.Item))
                    {
                        Require(f.Amount>0?a.Kind=="release-lot":a.Kind is "production" or "disposal",
                            "Tracked material requires an explicit lot or a same-day release on "+a.Id+".");
                    }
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
                { Id(category,"cost category"); Require(category!="shortfall","The shortfall category is reserved for order penalties."); Require(amount >= 0, "Negative cost on " + a.Id + "."); }
                CheckKind(a);
            }
            var metricIds=new HashSet<string>(StringComparer.Ordinal);
            Require((plan.Metrics?.Length??0)<=32,"Too many metrics.");
            foreach(var metric in plan.Metrics??[])
            {
                if(metric is null)throw new StudyException("Null impact metric.");
                Id(metric.Id,"metric");Id(metric.Unit,"metric.unit");
                Require(metricIds.Add(metric.Id)&&!string.IsNullOrWhiteSpace(metric.Source)&&metric.Source.Length<=512&&!metric.Source.Any(char.IsControl)&&
                    (metric.Limit is null||metric.Limit>=0)&&metric.Rates is not null&&metric.Rates.Count==ids.Count&&
                    metric.Rates.All(x=>ids.Contains(x.Key)&&x.Value>=0),"Impact metric requires documented nonnegative rates for every activity, including explicit zeros.");
            }
        }
        LotTrace.Validate(data);
        Require(plan?.ReduceLinkedCapacity!=true||plan.LinkedCapacityProof==true,"Linked reduction requires the linked capacity profile.");
        if(plan?.LinkedCapacityProof==true)LinkedCapacityProfile.Read(data);
        var totals = demand.OrderBy(p => p.Key.Site,StringComparer.Ordinal).ThenBy(p => p.Key.Item,StringComparer.Ordinal)
            .Select(p => new DemandTotal(p.Key.Site,p.Key.Item,p.Key.Unit,p.Value)).ToArray();
        return new(planNeeds.Count == 0, planNeeds.Count == 0 && costNeeds.Count == 0,
            planNeeds.Distinct().ToArray(), planNeeds.Concat(costNeeds).Distinct().ToArray(), totals,
            data.Orders.Length, plan?.Activities.Length ?? 0, days.Count);
    }

    private static bool Digest(string? value) => value is { Length:64 } && value.All(char.IsAsciiHexDigitLower);

    internal static void ValidateErpOrigin(ErpOrigin erp, string? currency, params string[] importers)
    {
        Require(importers.Contains(erp.Importer, StringComparer.Ordinal) && Digest(erp.ManifestSha256) &&
            erp.Files is { Length: > 0 and <= 4096 },"Invalid ERP lineage.");
        ValidateConversions(erp.UnitConversions,erp.CurrencyConversions,currency);
        var paths = new HashSet<string>(StringComparer.Ordinal);
        long bytes=0;
        foreach(var f in erp.Files)
        {
            Require(f is not null && !string.IsNullOrWhiteSpace(f.Path) && f.Path.Length <= 1024 &&
                !Path.IsPathRooted(f.Path) && !f.Path.Contains('\\') && !f.Path.Any(char.IsControl) &&
                f.Path.Split('/').All(p=>p is not ("" or "." or "..")) && paths.Add(f.Path) &&
                Digest(f.Sha256) && f.Bytes >= 0 && f.Bytes <= StudyWire.MaximumBytes - bytes,"Invalid ERP file identity.");
            bytes+=f!.Bytes;
        }
        if (erp.RateSources is not {} rates) return;
        Require(erp.Importer == "wowdi.industrial-erp/import-3", "Unsupported ERP field lineage.");
        var owners = new HashSet<(string Table,string Owner,string? Activity)>();
        foreach (var rate in rates)
        {
            Require(rate is not null && rate.Cell is not null && paths.Contains(rate.Cell.File) && rate.Cell.Record >= 2 &&
                (rate.Table == "orderPrices" && rate.Activity is null || rate.Table == "metricRates" && rate.Activity is not null) &&
                owners.Add((rate.Table,rate.Owner,rate.Activity)) && (rate.EffectiveThrough is null || rate.EffectiveFrom <= rate.EffectiveThrough) &&
                !string.IsNullOrWhiteSpace(rate.Source) && rate.Source.Length <= 512 && !rate.Source.Any(char.IsControl), "Invalid ERP rate lineage.");
            Id(rate!.Owner,"rate owner");
            if (rate.Activity is {} activity) Id(activity,"rate activity");
        }
    }

    internal static void ValidateConversions(UnitConversion[]? units,CurrencyConversion[]? currencies,string? targetCurrency)
    {
        bool Currency(string? c)=>c is {Length:3}&&c.All(x=>x is >= 'A' and <= 'Z');
        bool Source(string? s)=>!string.IsNullOrWhiteSpace(s)&&s.Length<=512&&!s.Any(char.IsControl);
        var unitTargets=new Dictionary<string,string>(StringComparer.Ordinal);
        Require((units?.Length??0)<=4096&&(currencies?.Length??0)<=4096,"Too many conversion rules.");
        foreach(var u in units??[])
        {
            if(u is null)throw new StudyException("Null unit conversion.");
            Id(u.Item,"conversion item");Id(u.FromUnit,"source unit");Id(u.ToUnit,"target unit");
            Require(u.FromUnit!=u.ToUnit&&u.Factor>0&&Source(u.Source)&&(u.EffectiveThrough is null||u.EffectiveThrough>=u.EffectiveFrom),
                "Invalid documented unit conversion.");
            Require(unitTargets.TryAdd(u.Item,u.ToUnit)||unitTargets[u.Item]==u.ToUnit,"One canonical unit per item is required.");
        }
        foreach(var c in currencies??[])
        {
            if(c is null)throw new StudyException("Null currency conversion.");
            Require(Currency(c.FromCurrency)&&Currency(c.ToCurrency)&&c.FromCurrency!=c.ToCurrency&&c.ToCurrency==targetCurrency&&
                c.Factor>0&&Source(c.Source)&&(c.EffectiveThrough is null||c.EffectiveThrough>=c.EffectiveFrom),"Invalid documented currency conversion.");
        }
        static bool Disjoint(IEnumerable<(DateOnly Start,DateOnly? End)> ranges)
        {
            DateOnly? end=null;bool first=true;
            foreach(var (start,next) in ranges.OrderBy(r=>r.Start))
            {if(!first&&(end is null||start<=end))return false;end=next;first=false;}
            return true;
        }
        Require((units??[]).GroupBy(u=>(u.Item,u.FromUnit)).All(g=>Disjoint(g.Select(u=>(u.EffectiveFrom,u.EffectiveThrough)))),
            "Overlapping unit conversion dates.");
        Require((currencies??[]).GroupBy(c=>c.FromCurrency).All(g=>Disjoint(g.Select(c=>(c.EffectiveFrom,c.EffectiveThrough)))),
            "Overlapping currency conversion dates.");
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
            "release-lot" => ValidLotRelease(a),
            "carry" or "transfer" => ValidMovement(a),
            _ => false
        };
        Require(valid, "Unsupported or inconsistent " + a.Kind + " activity " + a.Id + ".");
    }

    private static bool ValidLotRelease(Activity a)
    {
        if(a.Flows.Length!=2)return false;
        var from=a.Flows[0];var to=a.Flows[1];
        if(from.Amount>0)(from,to)=(to,from);
        return from.Lot is not null&&to.Lot is null&&from.Amount<0&&to.Amount==-from.Amount&&
            from.Item==to.Item&&from.Unit==to.Unit&&from.Site==to.Site&&from.Day==a.Day&&to.Day==a.Day;
    }

    private static bool ValidMovement(Activity a)
    {
        if (a.Flows.Length != 2) return false;
        var from = a.Flows[0]; var to = a.Flows[1];
        if (from.Amount > 0) (from,to) = (to,from);
        return from.Amount < 0 && from.Amount == -to.Amount && from.Item == to.Item && from.Unit == to.Unit && from.Lot==to.Lot &&
            from.Day == a.Day && to.Day >= from.Day &&
            (a.Kind == "carry" ? to.Site == from.Site && to.Day > from.Day : to.Site != from.Site);
    }
}
