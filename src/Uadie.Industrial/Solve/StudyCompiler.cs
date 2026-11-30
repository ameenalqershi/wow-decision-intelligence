using IndustrialGeneralMath;
using WowDi.Research.Sparse;

namespace WowDi.IndustrialPlanning;

internal static class StudyCompiler
{
    internal static LinearModel Compile(StudyData data, bool minimize, CancellationToken token, bool netCost=false,string? metricId=null,bool fefo=false)
    {
        var index = new Dictionary<string,int>(StringComparer.Ordinal);
        var names = new List<string>();
        var rhs = new List<Q>();
        var equal = new List<bool>();
        var terms = new List<List<(int,Q)>>();
        var variables = new List<Variable>();
        int Row(string key, bool equality)
        {
            if (index.TryGetValue(key,out var found)) return found;
            int i = names.Count;
            index.Add(key,i); names.Add(key); rhs.Add(0); equal.Add(equality); terms.Add([]);
            return i;
        }
        void Column(string id, Q lo, Q hi, bool integer, Q cost, Dictionary<int,Q> coefficients)
        {
            int j = variables.Count;
            variables.Add(new(id,lo,hi,integer,minimize ? cost : Q.Zero));
            foreach (var (i,coefficient) in coefficients)
                if (coefficient != 0) terms[i].Add((j,coefficient));
        }
        var budgetRates = (data.Planning!.Budgets ?? []).SelectMany(b => b.Categories.Select(k => (Category:k,Budget:b)))
            .ToLookup(entry => entry.Category,entry => entry.Budget,StringComparer.Ordinal);
        void AddBudgets(Dictionary<int,Q> coefficients, DateOnly day, string category, Q rate)
        {
            foreach (var b in budgetRates[category])
            {
                if (!b.Covers(day)) continue;
                int i = Row(Keys.Budget(b.Id),false);
                coefficients[i] = coefficients.GetValueOrDefault(i) + rate;
            }
        }

        foreach (var cap in data.Planning.Capacities ?? [])
            rhs[Row(Keys.Resource(cap.Resource,cap.Day),false)] = cap.Limit;
        foreach (var b in data.Planning.Budgets ?? [])
            rhs[Row(Keys.Budget(b.Id),false)] = b.Limit;
        var metrics=data.Planning.Metrics??[];
        foreach(var metric in metrics)if(metric.Limit is {} limit)rhs[Row(Keys.Metric(metric.Id),false)]=limit;
        Q offset=0;
        var expiry = fefo ? data.Lots!.ToDictionary(l=>l.Id,l=>l.ExpiresOn.DayNumber) : null;
        foreach (var order in data.Orders)
        {
            token.ThrowIfCancellationRequested();
            int i = Row(order.EligibleLots is null?Keys.Material(order):Keys.OrderRow(order.Id),true); rhs[i] += order.Quantity;
            Q weight=fefo ? (order.FefoPriority??Q.One)*(data.FefoScoring?.UnitWeights[order.Unit]??Q.One) : Q.Zero;
            if(fefo&&order.Lot is {} fixedLot)offset+=weight*order.Quantity*Q.Of(expiry![fixedLot]-order.Day.DayNumber);
            if(order.EligibleLots is {} eligible)foreach(var lot in eligible)
                Column(Keys.Allocation(order.Id,lot),0,order.Quantity,false,fefo ? weight*Q.Of(expiry![lot]-order.Day.DayNumber) : Q.Zero,new(){[i]=1,[Row(Keys.LotRow(order,lot),true)]=-1});
            if(netCost)offset-=order.Quantity*order.RevenuePerUnit!.Value;
            if (order.ShortfallPenalty is not Q penalty) continue;
            var coefficients = new Dictionary<int,Q> { [i] = 1 };
            AddBudgets(coefficients,order.Day,"shortfall",penalty);
            Column(Keys.Short(order.Id),0,order.Quantity - (order.MinimumDelivery ?? 0),false,!fefo&&metricId is null?penalty+(netCost?order.RevenuePerUnit!.Value:Q.Zero):Q.Zero,coefficients);
        }
        foreach (var a in data.Planning.Activities)
        {
            token.ThrowIfCancellationRequested();
            var coefficients = new Dictionary<int,Q>();
            foreach (var f in a.Flows)
            {
                int i = Row(Keys.Material(f),true);
                coefficients[i] = coefficients.GetValueOrDefault(i) + f.Amount;
            }
            foreach (var use in a.Uses ?? [])
            {
                int i = Row(Keys.Resource(use.Resource,use.Day),false);
                coefficients[i] = coefficients.GetValueOrDefault(i) + use.Amount;
            }
            Q cost = 0;
            if (a.Costs is not null)
                foreach (var (category,rate) in a.Costs) { cost += rate; AddBudgets(coefficients,a.Day,category,rate); }
            foreach(var metric in metrics)if(metric.Limit is not null)coefficients[Row(Keys.Metric(metric.Id),false)]=metric.Rates[a.Id];
            if(fefo)cost=0;
            if(metricId is not null)cost=metrics.Single(m=>m.Id==metricId).Rates[a.Id];
            Column(Keys.Activity(a.Id),a.Minimum,a.Maximum,a.Integer,cost,coefficients);
        }
        var rows = names.Select((id,i) => new LinearRow(id,equal[i] ? rhs[i] : null,rhs[i],terms[i].ToArray())).ToArray();
        return new(false,offset,variables.ToArray(),rows);
    }
}
