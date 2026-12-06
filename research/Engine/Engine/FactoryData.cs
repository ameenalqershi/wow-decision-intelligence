using System.Text.Json;
using WowDi.Research.Decomposition;

namespace WowDi.Research.Engine;

/// <summary>Factory planning data, test contract wowdi.engine.factory-plan/1. Tables follow the team's proposed future
/// layout (Products, Demand, Materials, BOM, Costs, Resources); stable string ids with foreign keys; one currency and
/// declared units; every demand figure carries its provenance (actual / forecast / assumption). Nothing is defaulted
/// or guessed: a missing or inconsistent fact rejects the request with its reason.</summary>
public sealed record FactoryData(
    string Currency,FactoryUnits Units,int Periods,
    IReadOnlyList<ProductRow> Products,IReadOnlyList<MaterialRow> Materials,IReadOnlyList<SupplierOfferRow> Offers,
    IReadOnlyList<CustomerRow> Customers,IReadOnlyList<DemandRow> Demand,
    IReadOnlyList<long> RegularHours,OvertimeRow Overtime,IReadOnlyList<long> TruckCapacity,
    IReadOnlyList<long> EnergyPrice,IReadOnlyList<long> EnergyCap,MaintenanceRow Maintenance,BudgetRow? Budgets,
    IReadOnlyDictionary<string,string> Sources,FinanceRow? Finance=null,ObjectiveSpec? Objectives=null);

/// <summary>Management objectives besides profit (phase 8). Weights convert each measure into the request currency per
/// unit (inventory: per unit of finished stock per period; energy: per kWh; lostSales: per unit not served; overtime: per
/// shift) — chosen by management, never by the engine. Limits are hard: no plan above a limit is ever proposed.</summary>
public sealed record ObjectiveSpec(IReadOnlyDictionary<string,long>? Weights,IReadOnlyDictionary<string,long>? Limits);

/// <summary>Phase 8 liquidity data (all amounts in the request currency, per period). The reserve is a hard limit set by
/// management: the engine never lowers it, and a plan whose cash balance falls below it in any period is not executable.
/// Payroll, fixed expenses, commitments (loan repayments, taxes, ...) and existing payables are paid in the period given;
/// scheduled collections are receivables already owed to the company. Sales are collected CustomerCollectionDelay periods
/// after delivery; purchases are paid SupplierPaymentDelay periods after ordering. Borrowing up to CreditLimit costs
/// CreditRateBp/10000 per period on the balance (paid next period). InventoryCapitalRateBp prices the capital tied up in
/// stock (planning cost, not a cash flow).</summary>
public sealed record FinanceRow(long OpeningCash,long Reserve,int SupplierPaymentDelay,int CustomerCollectionDelay,
    IReadOnlyList<long> Payroll,IReadOnlyList<long> FixedExpenses,IReadOnlyList<long> Commitments,IReadOnlyList<long> ExistingPayables,
    IReadOnlyList<long> ScheduledCollections,long CreditLimit,long CreditRateBp,long InventoryCapitalRateBp,string? Timing=null);

public sealed record FactoryUnits(string Quantity,string Time,string Energy);
public sealed record ProductRow(string Id,long UnitCost,long SetupCost,long Holding,long Goodwill,long Hours,long SetupHours,long Revenue,long Kwh,IReadOnlyDictionary<string,long> Bom,
    int? ShelfLife=null,long? BatchSize=null);
public sealed record MaterialRow(string Id,long Holding,long InitialStock);
public sealed record SupplierOfferRow(string Supplier,string Material,IReadOnlyList<long> Price,IReadOnlyList<long> Capacity);
public sealed record CustomerRow(string Id,long TransportCost);
public sealed record DemandRow(string Product,string Customer,int Period,long Quantity,string Provenance,string Source);
public sealed record OvertimeRow(long HoursPerShift,long CostPerShift,long MaxShifts);
public sealed record MaintenanceRow(int Window,long Hours,long Cost);
public sealed record BudgetRow(long Procurement,long Distribution,long Overtime);

public static class FactoryIntake
{
    public static readonly string[] Provenances=["actual","forecast","assumption"];
    public static readonly string[] RequiredSources=["products","materials","offers","customers","capacities","energy","maintenance"];
    const long Max=1_000_000_000;

    /// <summary>Parse strictly and validate; on success map onto the solver model (PlantV2) exactly.</summary>
    public static (PlantV2? Model,FactoryData? Data,List<string> Errors,ProvenanceSummary? Provenance) Admit(JsonElement data)
    {
        var errors=new List<string>();FactoryData? f;
        try{f=data.Deserialize<FactoryData>(Json.Options);}
        catch(JsonException ex){return (null,null,[$"malformed or unknown field: {ex.Message}"],null);}
        if(f is null)return (null,null,["empty data"],null);
        void Need(bool ok,string why){if(!ok)errors.Add(why);}
        Need(f.Currency is {Length:3}&&f.Currency.All(char.IsAsciiLetterUpper),"currency must be one ISO 4217 code (single currency per request)");
        Need(f.Units is not null&&f.Units.Quantity=="unit"&&f.Units.Time=="hour"&&f.Units.Energy=="kWh","units must be declared as quantity=unit, time=hour, energy=kWh");
        Need(f.Periods is >=1 and <=520,"periods must be 1..520");
        // provenance of every table that affects the decision (e.g. "ERP item master export 2026-11-30"); never assumed
        foreach(var table in RequiredSources.Concat(f.Budgets is null?[]:["budgets"]).Concat(f.Finance is null?[]:["finance"]))
            Need(f.Sources is not null&&f.Sources.TryGetValue(table,out var src)&&!string.IsNullOrWhiteSpace(src),$"sources.{table}: the origin of this table is required");
        if(errors.Count>0)return (null,null,errors,null);
        int T=f.Periods;
        bool Len(IReadOnlyList<long>? a,string name){if(a is null||a.Count!=T){errors.Add($"{name} must have one value per period ({T})");return false;}if(a.Any(v=>v<0||v>Max)){errors.Add($"{name} values must be 0..{Max}");return false;}return true;}
        Len(f.RegularHours,"regularHours");Len(f.TruckCapacity,"truckCapacity");Len(f.EnergyPrice,"energyPrice");Len(f.EnergyCap,"energyCap");
        Need(f.Products is {Count:>0},"at least one product");Need(f.Materials is {Count:>0},"at least one material");
        Need(f.Customers is {Count:>0},"at least one customer");Need(f.Offers is {Count:>0},"at least one supplier offer");
        if(errors.Count>0)return (null,null,errors,null);
        var pid=Ids(f.Products.Select(p=>p.Id),"product",errors);var mid=Ids(f.Materials.Select(m=>m.Id),"material",errors);var cid=Ids(f.Customers.Select(c=>c.Id),"customer",errors);
        var sid=f.Offers.Select(o=>o.Supplier).Distinct(StringComparer.Ordinal).Select((s,i)=>(s,i)).ToDictionary(x=>x.s,x=>x.i,StringComparer.Ordinal);
        foreach(var p in f.Products)
        {
            Need(p.Hours>0&&p.Kwh>0,$"product {p.Id}: hours and kwh per unit must be positive");
            Need(new[]{p.UnitCost,p.SetupCost,p.Holding,p.Goodwill,p.SetupHours,p.Revenue}.All(v=>v is >=0 and <=Max),$"product {p.Id}: costs/times must be 0..{Max}");
            Need(p.Bom is {Count:>0},$"product {p.Id}: bill of materials is empty");
            Need(p.ShelfLife is null or (>=1 and <=520),$"product {p.Id}: shelf life must be 1..520 periods (omit when unlimited)");
            Need(p.BatchSize is null or (>=1 and <=1_000_000),$"product {p.Id}: batch size must be 1..1e6");
            if(p.Bom is not null)foreach(var (m,q) in p.Bom){Need(mid.ContainsKey(m),$"product {p.Id}: BOM references unknown material {m}");Need(q is >0 and <=Max,$"product {p.Id}: BOM quantity for {m} must be positive");}
        }
        foreach(var m in f.Materials)Need(m.Holding>=0&&m.InitialStock>=0,$"material {m.Id}: holding and initial stock must be >= 0");
        foreach(var o in f.Offers)
        {
            Need(mid.ContainsKey(o.Material),$"offer {o.Supplier}/{o.Material}: unknown material");
            Len(o.Price,$"offer {o.Supplier}/{o.Material} price");Len(o.Capacity,$"offer {o.Supplier}/{o.Material} capacity");
        }
        Need(f.Offers.GroupBy(o=>(o.Supplier,o.Material)).All(g=>g.Count()==1),"duplicate supplier offer for the same material (contradictory prices)");
        foreach(var c in f.Customers)Need(c.TransportCost is >=0 and <=Max,$"customer {c.Id}: transport cost must be 0..{Max}");
        int a=0,fc=0,asm=0;
        foreach(var d in f.Demand)
        {
            Need(pid.ContainsKey(d.Product),$"demand: unknown product {d.Product}");Need(cid.ContainsKey(d.Customer),$"demand: unknown customer {d.Customer}");
            Need(d.Period>=0&&d.Period<T,$"demand {d.Product}/{d.Customer}: period {d.Period} outside 0..{T-1}");
            Need(d.Quantity is >=0 and <=Max,$"demand {d.Product}/{d.Customer}/{d.Period}: quantity must be 0..{Max}");
            Need(Provenances.Contains(d.Provenance),$"demand {d.Product}/{d.Customer}/{d.Period}: provenance must be actual, forecast or assumption");
            Need(!string.IsNullOrWhiteSpace(d.Source),$"demand {d.Product}/{d.Customer}/{d.Period}: source of the figure is required");
            if(d.Provenance=="actual")a++;else if(d.Provenance=="forecast")fc++;else if(d.Provenance=="assumption")asm++;
        }
        Need(f.Demand.GroupBy(d=>(d.Product,d.Customer,d.Period)).All(g=>g.Count()==1),"duplicate demand rows for the same product/customer/period (contradictory)");
        foreach(var p in f.Products)Need(f.Offers.Any(o=>p.Bom is not null&&p.Bom.ContainsKey(o.Material))||p.Bom is null,$"product {p.Id}: no supplier offers any of its materials");
        Need(f.Overtime is {HoursPerShift:>0,CostPerShift:>=0,MaxShifts:>=0},"overtime: hoursPerShift > 0, costPerShift >= 0, maxShifts >= 0");
        Need(f.Maintenance is not null&&f.Maintenance.Window>=1&&f.Maintenance.Window<=T&&f.Maintenance.Hours>=0&&f.Maintenance.Cost>=0,"maintenance: window 1..periods, hours and cost >= 0");
        if(f.Maintenance is not null&&f.RegularHours is {Count:>0})Need(f.RegularHours.All(h=>h>=f.Maintenance.Hours)||f.Maintenance.Window>1,"maintenance needs more hours than a single-period window offers");
        if(f.Budgets is {} b)Need(b.Procurement>=0&&b.Distribution>=0&&b.Overtime>=0,"budgets must be >= 0");
        if(f.Objectives is {} ob)
        {
            string[] keys=["inventory","energy","lostSales","overtime"];
            Need(ob.Weights is not null||ob.Limits is not null,"objectives: give weights and/or limits (or omit the section)");
            foreach(var k in (ob.Weights?.Keys??[]).Concat(ob.Limits?.Keys??[]))Need(keys.Contains(k),$"objectives: unknown measure '{k}' (known: {string.Join(", ",keys)})");
            Need((ob.Weights?.Values??[]).All(v=>v is >=0 and <=1_000_000),"objectives: weights must be 0..1e6 currency per unit");
            Need((ob.Limits?.Values??[]).All(v=>v is >=0 and <=Max),"objectives: limits must be >= 0");
        }
        if(f.Finance is {} fi)
        {
            Need(fi.OpeningCash is >=0 and <=Max&&fi.Reserve is >=0 and <=Max,"finance: opening cash and reserve must be 0..1e9 (the reserve is a management limit, never adjusted by the engine)");
            Need(fi.SupplierPaymentDelay>=0&&fi.SupplierPaymentDelay<=T&&fi.CustomerCollectionDelay>=0&&fi.CustomerCollectionDelay<=T,"finance: payment and collection delays must be 0..periods");
            Need(fi.Timing is "end-of-period" or "outflows-first","finance.timing must be stated: end-of-period (flows of a period are netted) or outflows-first (payments leave before collections arrive); it is never assumed");
            Need(fi.CreditLimit is >=0 and <=Max&&fi.CreditRateBp is >=0 and <=10000&&fi.InventoryCapitalRateBp is >=0 and <=10000,"finance: credit limit 0..1e9, rates 0..10000 basis points per period");
            Len(fi.Payroll,"finance.payroll");Len(fi.FixedExpenses,"finance.fixedExpenses");Len(fi.Commitments,"finance.commitments");
            Len(fi.ExistingPayables,"finance.existingPayables");Len(fi.ScheduledCollections,"finance.scheduledCollections");
        }
        if(errors.Count>0)return (null,null,errors,null);
        return (Map(f,pid,mid,cid,sid),f,errors,new(a,fc,asm));
    }

    static Dictionary<string,int> Ids(IEnumerable<string> ids,string what,List<string> errors)
    {
        var d=new Dictionary<string,int>(StringComparer.Ordinal);
        foreach(var id in ids){if(string.IsNullOrWhiteSpace(id)||id.Length>64){errors.Add($"{what} id must be 1..64 characters");continue;}if(!d.TryAdd(id,d.Count))errors.Add($"duplicate {what} id {id}");}
        return d;
    }

    static PlantV2 Map(FactoryData f,Dictionary<string,int> pid,Dictionary<string,int> mid,Dictionary<string,int> cid,Dictionary<string,int> sid)
    {
        int P=pid.Count,M=mid.Count,V=sid.Count,C=cid.Count,T=f.Periods;
        var g=new PlantV2{P=P,T=T,Mat=M,V=V,C=C,Scenario="request"};
        g.Bom=new long[P,M];g.Dem=new long[P,C,T];
        g.UnitCost=new long[P];g.SetupCost=new long[P];g.HoldFg=new long[P];g.Goodwill=new long[P];g.Hours=new long[P];g.SetupHours=new long[P];g.Revenue=new long[P];g.Kwh=new long[P];
        foreach(var p in f.Products)
        {
            int i=pid[p.Id];g.UnitCost[i]=p.UnitCost;g.SetupCost[i]=p.SetupCost;g.HoldFg[i]=p.Holding;g.Goodwill[i]=p.Goodwill;g.Hours[i]=p.Hours;g.SetupHours[i]=p.SetupHours;
            g.Revenue[i]=p.Revenue;g.Kwh[i]=p.Kwh;foreach(var (m,q) in p.Bom)g.Bom[i,mid[m]]=q;
        }
        g.HoldRaw=new long[M];g.InitRaw=new long[M];foreach(var m in f.Materials){g.HoldRaw[mid[m.Id]]=m.Holding;g.InitRaw[mid[m.Id]]=m.InitialStock;}
        g.Price=new long[V,M];g.SupCap=new long[V,M,T];g.PriceT=new long[V,M,T];
        foreach(var o in f.Offers){int v=sid[o.Supplier],m=mid[o.Material];g.Price[v,m]=o.Price[0];for(int t=0;t<T;t++){g.PriceT[v,m,t]=o.Price[t];g.SupCap[v,m,t]=o.Capacity[t];}}
        g.Transport=new long[C];foreach(var c in f.Customers)g.Transport[cid[c.Id]]=c.TransportCost;
        foreach(var d in f.Demand)g.Dem[pid[d.Product],cid[d.Customer],d.Period]=d.Quantity;
        g.RegHours=f.RegularHours.ToArray();g.TruckCap=f.TruckCapacity.ToArray();g.EPrice=f.EnergyPrice.ToArray();g.ECap=f.EnergyCap.ToArray();
        g.OtHours=f.Overtime.HoursPerShift;g.OtCost=f.Overtime.CostPerShift;g.OtMax=f.Overtime.MaxShifts;g.XMax=100_000;
        g.MaintWindow=f.Maintenance.Window;g.MaintHours=f.Maintenance.Hours;g.MaintCost=f.Maintenance.Cost;
        if(f.Budgets is {} b){g.BudProc=b.Procurement;g.BudDist=b.Distribution;g.BudHr=b.Overtime;}
        if(f.Products.Any(p=>p.ShelfLife is not null))g.ShelfLife=f.Products.Select(p=>p.ShelfLife??0).ToArray();
        if(f.Products.Any(p=>p.BatchSize is >1))g.BatchSize=f.Products.Select(p=>p.BatchSize??1).ToArray();
        if(f.Objectives is {} ob)
        {
            long W(string k)=>ob.Weights?.GetValueOrDefault(k)??0;long? L(string k)=>ob.Limits is not null&&ob.Limits.TryGetValue(k,out var v)?v:null;
            g.WInventory=W("inventory");g.WEnergy=W("energy");g.WLost=W("lostSales");g.WOvertime=W("overtime");
            g.MaxInventory=L("inventory");g.MaxEnergy=L("energy");g.MaxLost=L("lostSales");g.MaxOvertime=L("overtime");
        }
        if(f.Finance is {} fi)
        {
            g.CashHeadroom=fi.OpeningCash-fi.Reserve;g.ReceivableDelay=fi.CustomerCollectionDelay;g.PayDelay=fi.SupplierPaymentDelay;
            g.ScheduledNetOut=Enumerable.Range(0,T).Select(t=>fi.Payroll[t]+fi.FixedExpenses[t]+fi.Commitments[t]+fi.ExistingPayables[t]-fi.ScheduledCollections[t]).ToArray();
            g.CreditLimit=fi.CreditLimit;g.CreditRateBp=fi.CreditRateBp;
            g.InflowsAfterOutflows=fi.Timing=="outflows-first";g.ScheduledIn=fi.ScheduledCollections.ToArray();
            if(fi.InventoryCapitalRateBp>0)
            {   // capital tied up in stock: planning surcharge on holding (valued at cost), excluded from the cash rows
                g.CashHoldFg=(long[])g.HoldFg.Clone();g.CashHoldRaw=(long[])g.HoldRaw.Clone();
                long Raw(int m)=>Enumerable.Range(0,V).Where(v=>g.SupCap[v,m,0]>0).Select(v=>g.PriceT[v,m,0]).DefaultIfEmpty(Enumerable.Range(0,V).Min(v=>g.PriceT[v,m,0])).Min();
                for(int m=0;m<M;m++)g.HoldRaw[m]+=(Raw(m)*fi.InventoryCapitalRateBp+9999)/10000;
                for(int p=0;p<P;p++){long val=g.UnitCost[p];for(int m=0;m<M;m++)val+=g.Bom[p,m]*Raw(m);g.HoldFg[p]+=(val*fi.InventoryCapitalRateBp+9999)/10000;}
            }
        }
        return g;
    }

    /// <summary>Synthetic request data from a generated plant (test data only; provenance: forecast for the second half).</summary>
    public static FactoryData FromPlant(PlantV2 g,string currency="SAR")
    {
        string P(int i)=>$"P{i:000}";string Mt(int i)=>$"M{i:000}";string S(int i)=>$"S{i:00}";string Cu(int i)=>$"C{i:00}";
        var products=Enumerable.Range(0,g.P).Select(p=>new ProductRow(P(p),g.UnitCost[p],g.SetupCost[p],g.HoldFg[p],g.Goodwill[p],g.Hours[p],g.SetupHours[p],g.Revenue[p],g.Kwh[p],
            Enumerable.Range(0,g.Mat).Where(m=>g.Bom[p,m]>0).ToDictionary(m=>Mt(m),m=>g.Bom[p,m]))).ToList();
        var materials=Enumerable.Range(0,g.Mat).Select(m=>new MaterialRow(Mt(m),g.HoldRaw[m],g.InitRaw[m])).ToList();
        var offers=new List<SupplierOfferRow>();
        for(int v=0;v<g.V;v++)for(int m=0;m<g.Mat;m++)offers.Add(new(S(v),Mt(m),Enumerable.Range(0,g.T).Select(t=>g.PriceT[v,m,t]).ToList(),Enumerable.Range(0,g.T).Select(t=>g.SupCap[v,m,t]).ToList()));
        var demand=new List<DemandRow>();
        for(int p=0;p<g.P;p++)for(int c=0;c<g.C;c++)for(int t=0;t<g.T;t++)if(g.Dem[p,c,t]>0)
            demand.Add(new(P(p),Cu(c),t,g.Dem[p,c,t],t<g.T/2?"actual":"forecast",t<g.T/2?"order-book (synthetic)":"forecast model (synthetic)"));
        return new(currency,new("unit","hour","kWh"),g.T,products,materials,offers,Enumerable.Range(0,g.C).Select(c=>new CustomerRow(Cu(c),g.Transport[c])).ToList(),
            demand,g.RegHours.ToList(),new(g.OtHours,g.OtCost,g.OtMax),g.TruckCap.ToList(),g.EPrice.ToList(),g.ECap.ToList(),new(g.MaintWindow,g.MaintHours,g.MaintCost),
            g.BudProc is {} bp?new(bp,g.BudDist!.Value,g.BudHr!.Value):null,
            RequiredSources.Concat(g.BudProc is null?[]:["budgets"]).ToDictionary(k=>k,k=>$"synthetic test data ({k})"));
    }
}
