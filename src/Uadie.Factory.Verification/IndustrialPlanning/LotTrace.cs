using WowDi.Research.Sparse;
namespace WowDi.IndustrialPlanning;

public sealed record LotInput(string Lot,string Item,string Unit,Q Quantity);
public sealed record LotOrigin(string Lot,string Activity,string Kind,Q Quantity,LotInput[] Inputs);
public sealed record TracedDelivery(string Order,string Lot,Q Quantity,string[] AncestorLots);
public sealed record LotTraceReport(LotOrigin[] Origins,TracedDelivery[] Deliveries);

// Lot identity is preserved across movement and every transformation has a
// unique declared producer. This is conservative batch ancestry, not an
// assertion of fractional composition or of observed physical execution.
internal static class LotTrace
{
    internal static void Validate(StudyData d)
    {
        if(d.TraceLots!=true)return;
        var lots=d.Lots??[];
        if(lots.Length is <1 or >2048||d.Orders.Length>2048||
            d.Planning is not {} p||p.Activities.Length>2048)
            throw new NotSupportedException("Strict lot trace dimensions.");
        var origins=new Dictionary<string,Activity>(StringComparer.Ordinal);
        foreach(var a in p.Activities)
        {
            Admission.Require(a.Kind!="release-lot"&&a.Flows.All(f=>f.Lot is not null),"Strict lot trace forbids pooling or untagged flows.");
            if(a.Kind=="production")Admission.Require(a.Flows.Any(f=>f.Amount<0),"Traceable production needs explicit input lots.");
            if(a.Kind is "opening" or "purchase" or "production")
                foreach(var f in a.Flows.Where(f=>f.Amount>0))
                    Admission.Require(origins.TryAdd(f.Lot!,a),"A lot must have one unique origin flow.");
        }
        Admission.Require(lots.All(l=>origins.ContainsKey(l.Id)),"Every declared trace lot needs an origin.");
        Admission.Require(d.Orders.All(o=>o.Lot is not null||o.EligibleLots is not null),"Strict trace requires a lot for each order.");
        if(d.Orders.Sum(o=>(long)(o.EligibleLots?.Length??0))>65536)throw new NotSupportedException("Lot allocation arc budget.");
        // Kahn topological check: all potential transformations must be acyclic.
        var incoming=lots.ToDictionary(l=>l.Id,_=>0,StringComparer.Ordinal);
        var outgoing=lots.ToDictionary(l=>l.Id,_=>new List<string>(),StringComparer.Ordinal);
        foreach(var (lot,a) in origins)
            foreach(var input in a.Flows.Where(f=>f.Amount<0).Select(f=>f.Lot!).Distinct(StringComparer.Ordinal))
            {
                incoming[lot]++;
                outgoing[input].Add(lot);
            }
        var ready=new Queue<string>(incoming.Where(x=>x.Value==0).Select(x=>x.Key));
        int visited=0;
        while(ready.TryDequeue(out var id))
        {
            visited++;
            foreach(var next in outgoing[id])if(--incoming[next]==0)ready.Enqueue(next);
        }
        Admission.Require(visited==lots.Length,"Cyclic lot genealogy.");
    }
    internal static LotTraceReport Build(StudyData d,StudyEvidence proof,StudyVerdict verdict,CancellationToken ct)
    {
        var origins=new Dictionary<string,LotOrigin>(StringComparer.Ordinal);
        foreach(var a in d.Planning!.Activities)
        {
            ct.ThrowIfCancellationRequested();
            Q x=proof.Decisions.GetValueOrDefault(Keys.Activity(a.Id));
            if(x==0||a.Kind is not ("opening" or "purchase" or "production"))continue;
            var inputs=a.Flows.Where(f=>f.Amount<0).GroupBy(f=>f.Lot!,StringComparer.Ordinal)
                .Select(g=>new LotInput(g.Key,g.First().Item,g.First().Unit,-x*g.Aggregate(Q.Zero,(sum,f)=>sum+f.Amount))).ToArray();
            foreach(var f in a.Flows.Where(f=>f.Amount>0))
                origins.Add(f.Lot!,new(f.Lot!,a.Id,a.Kind,x*f.Amount,inputs));
        }
        var deliveries=new List<TracedDelivery>();
        foreach(var o in d.Orders)
        {
            ct.ThrowIfCancellationRequested();
            var allocations=o.EligibleLots is {} eligible?eligible.Select(lot=>(Lot:lot,Quantity:proof.Decisions.GetValueOrDefault(Keys.Allocation(o.Id,lot)))).Where(x=>x.Quantity>0):new[]{(Lot:o.Lot!,Quantity:verdict.Delivered![o.Id])};
            foreach(var (lot,delivered) in allocations)
            {
            var ancestors=new HashSet<string>(StringComparer.Ordinal);
            if(delivered>0)
            {
                var pending=new Stack<string>();pending.Push(lot);
                while(pending.TryPop(out var id))
                {
                    ct.ThrowIfCancellationRequested();
                    if(!ancestors.Add(id))continue;
                    if(!origins.TryGetValue(id,out var origin))throw new StudyException("Delivered lot lacks executed origin.");
                    foreach(var input in origin.Inputs)pending.Push(input.Lot);
                }
                ancestors.Remove(lot);
            }
            deliveries.Add(new(o.Id,lot,delivered,ancestors.Order(StringComparer.Ordinal).ToArray()));
            }
        }
        return new(origins.Values.OrderBy(x=>x.Lot,StringComparer.Ordinal).ToArray(),deliveries.ToArray());
    }
}
