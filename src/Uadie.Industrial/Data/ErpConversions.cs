using WowDi.Research.Sparse;

namespace WowDi.IndustrialPlanning;

internal sealed class ErpConversions
{
    private readonly ILookup<(string Item,string FromUnit),UnitConversion> unitRules;
    private readonly Dictionary<string,string> targetUnits;
    private readonly ILookup<string,CurrencyConversion> fxRules;
    private readonly string? targetCurrency;

    public ErpConversions(UnitConversion[]? units, CurrencyConversion[]? currencies, string? targetCurrency)
    {
        Admission.ValidateConversions(units, currencies, targetCurrency);
        this.targetCurrency = targetCurrency;
        unitRules = (units ?? []).ToLookup(u => (u.Item, u.FromUnit));
        targetUnits = (units ?? []).GroupBy(u => u.Item, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().ToUnit, StringComparer.Ordinal);
        fxRules = (currencies ?? []).ToLookup(c => c.FromCurrency, StringComparer.Ordinal);
    }

    public (string Unit, Q Factor) Unit(string item, string unit, DateOnly day)
    {
        if (!targetUnits.TryGetValue(item, out var target) || target == unit) return (unit, 1);
        var rates = unitRules[(item, unit)].Where(u => day >= u.EffectiveFrom && (u.EffectiveThrough is null || day <= u.EffectiveThrough)).ToArray();
        if (rates.Length != 1) throw new StudyException($"Provide a documented dated unit conversion for {item} from {unit} to {target}.");
        return (target, rates[0].Factor);
    }

    public Q Money(Q amount, string? currency, DateOnly? day)
    {
        if (currency is null || currency == targetCurrency) return amount;
        if (currency.Length != 3 || !currency.All(c => c is >= 'A' and <= 'Z') || targetCurrency is null)
            throw new StudyException("Declare a valid source currency and common target currency.");
        if (day is null) throw new StudyException("Provide an explicit effective date for foreign-currency values.");
        var rates = fxRules[currency].Where(r => day >= r.EffectiveFrom && (r.EffectiveThrough is null || day <= r.EffectiveThrough)).ToArray();
        if (rates.Length != 1) throw new StudyException($"Provide a documented dated currency conversion from {currency} to {targetCurrency}.");
        return amount * rates[0].Factor;
    }
}
