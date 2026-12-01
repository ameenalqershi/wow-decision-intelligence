using WowDi.Research.Sparse;

namespace WowDi.IndustrialPlanning;

public sealed record CsvManifest(string Schema, string TenantId, string ModelId, string RevisionId,
    CsvTable[] Tables, string? Currency = null, UnitConversion[]? UnitConversions = null, CurrencyConversion[]? CurrencyConversions = null,
    bool? TraceLots = null, ErpFileIdentity[]? ExpectedFiles = null, FefoScoring? FefoScoring = null);

public static class ErpImport
{
    private static readonly Dictionary<string,ErpFields> Fields = new()
    {
        ["orders"] = new("id item unit day quantity", "site minimumDelivery shortfallPenalty revenuePerUnit currency lot fefoPriority"),
        ["orderLots"] = new("order lot"),
        ["orderPrices"] = new("order unit rate effectiveFrom source", "currency effectiveThrough"),
        ["activities"] = new("id kind day maximum", "minimum integer costsKnown"),
        ["flows"] = new("activity item unit day amount", "site lot"),
        ["lots"] = new("id item unit availableFrom expiresOn", "qualityStatus"),
        ["uses"] = new("activity resource unit day amount"),
        ["costs"] = new("activity category", "rate currency"),
        ["capacities"] = new("resource unit day limit"),
        ["budgets"] = new("id limit", "from through currency rateDate"),
        ["budgetCategories"] = new("budget category"),
        ["metrics"] = new("id unit source", "limit"),
        ["metricRates"] = new("metric activity rate", "effectiveFrom effectiveThrough")
    };

    private sealed record Draft(string Id, string Kind, DateOnly Day, Q Max, Q Min, bool Integral, bool Known);
    private sealed record BudgetDraft(string Id, Q Limit, DateOnly? From, DateOnly? Through);
    private sealed record CostDraft(Q? Rate, string? Currency);
    private sealed record DatedRate(DateOnly From, DateOnly? Through, Q Rate, ErpCellSource Cell, string? Source = null, string? Unit = null, string? Currency = null);

    private static DatedRate Effective(List<DatedRate> ranges, DateOnly day, string key)
    {
        DatedRate? selected = null, previous = null;
        foreach (var rate in ranges.OrderBy(r => r.From))
        {
            Admission.Require(rate.Rate >= 0 && (rate.Through is null || rate.From <= rate.Through) &&
                (previous is null || previous.Through is {} end && end < rate.From), "Invalid or overlapping rate for " + key + ".");
            if (day >= rate.From && (rate.Through is null || day <= rate.Through)) selected = rate;
            previous = rate;
        }
        return selected ?? throw new StudyException($"No authorized rate covers {day:yyyy-MM-dd} for {key}.");
    }

    public static byte[] Import(string manifestPath, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var manifestBytes = StudyWire.ReadFile(manifestPath);
        var manifest = StudyWire.Decode<CsvManifest>(manifestBytes);
        Admission.Require(manifest.Schema is "wowdi.industrial-csv/1" or "wowdi.industrial-erp/1", "Invalid industrial ERP manifest.");
        var conversions = new ErpConversions(manifest.UnitConversions, manifest.CurrencyConversions, manifest.Currency);
        var source = new ErpTableSource(manifestPath, manifest.Schema == "wowdi.industrial-erp/1", false, token);

        var orders = new List<Order>();
        var lots = new List<MaterialLot>();
        var activities = new List<Draft>();
        var capacities = new List<Capacity>();
        var budgets = new List<BudgetDraft>();
        var flows = new Dictionary<string,List<Flow>>();
        var uses = new Dictionary<string,List<Use>>();
        var costs = new Dictionary<string,Dictionary<string,CostDraft>>();
        var categories = new Dictionary<string,List<string>>();
        var eligible = new Dictionary<string,List<string>>();
        var prices = new Dictionary<string,List<DatedRate>>();
        var lineage = new List<ErpRateSource>();
        var metrics = new Dictionary<string,ImpactMetric>();
        var impacts = new Dictionary<(string Metric,string Activity),List<DatedRate>>();

        source.Read(manifest.Tables, Fields, (kind, row) =>
        {
            string Site() => row.Value("site") ?? "default";
            string? Currency() => row.Mapped("currency") ? row.Text("currency") : manifest.Currency;
            switch (kind)
            {
                case "orders":
                {
                    string item = row.Text("item");
                    var day = row.Date("day");
                    var (unit, factor) = conversions.Unit(item, row.Text("unit"), day);
                    Q? UnitPrice(string key) => row.OptionalNumber(key) is {} n ? conversions.Money(n, Currency(), day) / factor : null;
                    orders.Add(new(row.Text("id"), item, unit, day, row.Number("quantity") * factor, Site(),
                        row.OptionalNumber("minimumDelivery") * factor, UnitPrice("shortfallPenalty"), UnitPrice("revenuePerUnit"), row.Value("lot"), FefoPriority:row.Mapped("fefoPriority")?row.Number("fefoPriority"):null));
                    break;
                }
                case "orderLots":
                    Append(eligible, row.Text("order"), row.Text("lot"));
                    break;
                case "orderPrices":
                    string reference = row.Text("source");
                    Admission.Require(!string.IsNullOrWhiteSpace(reference) && reference.Length <= 512 && !reference.Any(char.IsControl), "Invalid selling price source.");
                    Append(prices, row.Text("order"), new DatedRate(row.Date("effectiveFrom"), row.OptionalDate("effectiveThrough"),
                        row.Number("rate"), row.CellSource("rate"), reference, row.Text("unit"), Currency()));
                    break;
                case "capacities":
                    capacities.Add(new(row.Text("resource"), row.Text("unit"), row.Date("day"), row.Number("limit")));
                    break;
                case "activities":
                    activities.Add(new(row.Text("id"), row.Text("kind"), row.Date("day"), row.Number("maximum"),
                        row.OptionalNumber("minimum") ?? 0, row.Flag("integer"), row.Flag("costsKnown")));
                    break;
                case "flows":
                {
                    string item = row.Text("item");
                    var day = row.Date("day");
                    var (unit, factor) = conversions.Unit(item, row.Text("unit"), day);
                    Append(flows, row.Text("activity"), new Flow(item, unit, day, row.Number("amount") * factor, Site(), row.Value("lot")));
                    break;
                }
                case "lots":
                {
                    string item = row.Text("item");
                    var day = row.Date("availableFrom");
                    var (unit, _) = conversions.Unit(item, row.Text("unit"), day);
                    lots.Add(new(row.Text("id"), item, unit, day, row.Date("expiresOn"),row.Mapped("qualityStatus")?row.Text("qualityStatus"):null));
                    break;
                }
                case "uses":
                    Append(uses, row.Text("activity"), new Use(row.Text("resource"), row.Text("unit"), row.Date("day"), row.Number("amount")));
                    break;
                case "costs":
                    string id = row.Text("activity");
                    if (!costs.TryGetValue(id, out var rates)) costs[id] = rates = [];
                    Admission.Require(rates.TryAdd(row.Text("category"), new(row.OptionalNumber("rate"), Currency())), "Repeated activity cost category.");
                    break;
                case "budgets":
                    var from = row.OptionalDate("from");
                    budgets.Add(new(row.Text("id"), conversions.Money(row.Number("limit"), Currency(), row.OptionalDate("rateDate") ?? from),
                        from, row.OptionalDate("through")));
                    break;
                case "budgetCategories":
                    Append(categories, row.Text("budget"), row.Text("category"));
                    break;
                case "metrics":
                    var metric = new ImpactMetric(row.Text("id"), row.Text("unit"), row.Text("source"), [], row.OptionalNumber("limit"));
                    Admission.Require(metrics.TryAdd(metric.Id, metric) && metrics.Count <= 32, "Duplicate metric or metric count exceeded.");
                    break;
                case "metricRates":
                    Append(impacts, (row.Text("metric"), row.Text("activity")), new DatedRate(row.OptionalDate("effectiveFrom") ?? DateOnly.MinValue,
                        row.OptionalDate("effectiveThrough"), row.Number("rate"), row.CellSource("rate")));
                    break;
            }
        });

        var orderIds = orders.Select(o => o.Id).ToHashSet();
        var days = new Dictionary<string,DateOnly>();
        foreach (var a in activities) Admission.Require(days.TryAdd(a.Id, a.Day), "Duplicate activity " + a.Id + ".");
        var budgetIds = budgets.Select(b => b.Id).ToHashSet();
        Admission.Require(flows.Keys.Concat(uses.Keys).Concat(costs.Keys).All(days.ContainsKey) && categories.Keys.All(budgetIds.Contains) &&
            eligible.Keys.Concat(prices.Keys).All(orderIds.Contains), "ERP child row references an unknown parent.");
        foreach (var ((metric, activity), rates) in impacts)
        {
            token.ThrowIfCancellationRequested();
            if (!metrics.TryGetValue(metric, out var definition) || !days.TryGetValue(activity, out var day))
                throw new StudyException("Impact rate references an unknown metric or activity.");
            var applied = Effective(rates, day, metric + "/" + activity);
            definition.Rates.Add(activity, applied.Rate);
            lineage.Add(new("metricRates", metric, applied.Cell, applied.From, definition.Source, activity, applied.Through));
        }

        Order AttachTerms(Order o)
        {
            token.ThrowIfCancellationRequested();
            Q? revenue = o.RevenuePerUnit;
            if (prices.TryGetValue(o.Id, out var schedule))
            {
                Admission.Require(revenue is null && manifest.Currency is not null, "Duplicate selling price sources or missing reporting currency.");
                var price = Effective(schedule, o.Day, o.Id);
                var (unit, factor) = conversions.Unit(o.Item, price.Unit!, o.Day);
                Admission.Require(unit == o.Unit, "Order price unit does not match " + o.Id + ".");
                revenue = conversions.Money(price.Rate, price.Currency, o.Day) / factor;
                lineage.Add(new("orderPrices", o.Id, price.Cell, price.From, price.Source!, EffectiveThrough:price.Through));
            }
            return o with { RevenuePerUnit = revenue, EligibleLots = eligible.GetValueOrDefault(o.Id)?.ToArray() };
        }
        Dictionary<string,Q>? Rates(Draft a)
        {
            if (!costs.TryGetValue(a.Id, out var rates)) return a.Known ? [] : null;
            if (rates.Values.Any(r => r.Rate is null)) return null;
            return rates.ToDictionary(r => r.Key, r => conversions.Money(r.Value.Rate!.Value, r.Value.Currency, a.Day), StringComparer.Ordinal);
        }

        bool planning = manifest.Tables.Any(t => t.Kind == "activities");
        Admission.Require(planning || manifest.Tables.All(t => t.Kind is "orders" or "orderPrices" or "orderLots" or "lots"), "Expected an activities table for planning data.");
        var plan = planning ? new ProductionPlan(activities.Select(a => new Activity(a.Id, a.Kind, a.Day, a.Max,
            flows.GetValueOrDefault(a.Id)?.ToArray() ?? [], a.Min, a.Integral, uses.GetValueOrDefault(a.Id)?.ToArray(), Rates(a))).ToArray(),
            capacities.ToArray(), budgets.Select(b => new Budget(b.Id, categories.GetValueOrDefault(b.Id)?.ToArray() ?? [], b.Limit, b.From, b.Through)).ToArray(),
            metrics.Count == 0 ? null : metrics.Values.ToArray()) : null;
        var normalizedOrders = orders.Select(AttachTerms).ToArray();
        bool extended = manifest.FefoScoring is not null || manifest.ExpectedFiles is not null || manifest.TraceLots.HasValue ||
            manifest.Tables.Any(t => t.Kind is "orderLots" or "orderPrices" or "metrics" or "metricRates" ||
                t.Kind == "orders" && (t.Columns.ContainsKey("lot") || t.Constants?.ContainsKey("lot") == true || t.Columns.ContainsKey("fefoPriority") || t.Constants?.ContainsKey("fefoPriority") == true) ||
                t.Kind == "lots" && (t.Columns.ContainsKey("qualityStatus") || t.Constants?.ContainsKey("qualityStatus") == true));
        var origin = source.Origin(extended ? "wowdi.industrial-erp/import-3" : "wowdi.industrial-erp/import-2",
            manifestBytes, manifest.ExpectedFiles, manifest.UnitConversions, manifest.CurrencyConversions)
            with { RateSources = lineage.Count == 0 ? null : lineage.ToArray() };
        var data = new StudyData(StudyWire.Version, manifest.TenantId, manifest.ModelId, manifest.RevisionId, normalizedOrders,
            manifest.Currency, plan, origin, Lots: lots.Count == 0 ? null : lots.ToArray(), TraceLots: manifest.TraceLots, FefoScoring:manifest.FefoScoring);
        Admission.Check(data);
        var result = StudyWire.Encode(data);
        Admission.Require(result.Length <= StudyWire.MaximumBytes, "Normalized study exceeds 128 MiB.");
        return result;
    }

    internal static void Append<TKey,TValue>(Dictionary<TKey,List<TValue>> rows, TKey parent, TValue row) where TKey : notnull
    {
        if (!rows.TryGetValue(parent, out var list)) rows[parent] = list = [];
        list.Add(row);
    }
}
