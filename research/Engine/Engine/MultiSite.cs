using System.Text.Json;
using ScaleBench;
using WowDi.Research.Certificates;
using WowDi.Research.Sparse;

namespace WowDi.Research.Engine;

/// <summary>Multi-site company (phase 8): several plants (own capacity per period, labour and energy cost per hour,
/// product eligibility, outages), several warehouses (capacity, holding cost), plant→warehouse shipments and
/// warehouse→warehouse transfers (one period in transit), customer deliveries from warehouses, a shared fleet capacity,
/// per-plant budgets and a central budget. Objective (minimise): production + shipping + transfers + delivery + holding
/// + lost-sales penalty − revenue. Every plant's cost is reported separately so that improving one site at the expense of
/// another is visible.</summary>
public sealed record MsSite(string Id,IReadOnlyList<long> Hours,long CostPerHour,long Budget);
public sealed record MsWarehouse(string Id,long Capacity,long Holding,IReadOnlyDictionary<string,long> InitialStock);
public sealed record MsProduct(string Id,IReadOnlyDictionary<string,long> HoursAt,long MaterialCost,long Revenue,long LostSalePenalty);
public sealed record MsLane(string From,string To,long CostPerUnit);
public sealed record MsDemand(string Customer,string Product,int Period,long Quantity);
public sealed record MultiSiteData(int Periods,IReadOnlyList<MsSite> Sites,IReadOnlyList<MsWarehouse> Warehouses,IReadOnlyList<MsProduct> Products,
    IReadOnlyList<string> Customers,IReadOnlyList<MsLane> Lanes,IReadOnlyList<MsDemand> Demand,IReadOnlyList<long> Fleet,long CentralBudget);

/// <summary>Column layout and model. Lanes: site→warehouse (ship), warehouse→warehouse (transfer), warehouse→customer (deliver);
/// a missing lane means the movement is impossible.</summary>
public sealed class MultiSite
{
    public readonly MultiSiteData D;public readonly int S,W,P,C,T;
    public readonly Dictionary<(string,string),long> Lane;
    readonly Dictionary<string,int> sid,wid,pid,cid;
    public MultiSite(MultiSiteData d)
    {
        D=d;S=d.Sites.Count;W=d.Warehouses.Count;P=d.Products.Count;C=d.Customers.Count;T=d.Periods;
        Lane=d.Lanes.ToDictionary(l=>(l.From,l.To),l=>l.CostPerUnit);
        sid=Ix(d.Sites.Select(s=>s.Id));wid=Ix(d.Warehouses.Select(w=>w.Id));pid=Ix(d.Products.Select(p=>p.Id));cid=Ix(d.Customers);
        static Dictionary<string,int> Ix(IEnumerable<string> ids)=>ids.Select((x,i)=>(x,i)).ToDictionary(z=>z.x,z=>z.i,StringComparer.Ordinal);
    }
    public long Dem(int c,int p,int t)=>D.Demand.Where(x=>x.Customer==D.Customers[c]&&x.Product==D.Products[p].Id&&x.Period==t).Sum(x=>x.Quantity);
    public long HoursAt(int s,int p)=>D.Products[p].HoursAt.GetValueOrDefault(D.Sites[s].Id);   // 0 = not eligible
    public long? ShipCost(int s,int w)=>Lane.TryGetValue((D.Sites[s].Id,D.Warehouses[w].Id),out var c)?c:null;
    public long? TransferCost(int a,int b)=>a==b?null:Lane.TryGetValue((D.Warehouses[a].Id,D.Warehouses[b].Id),out var c)?c:null;
    public long? DeliverCost(int w,int c)=>Lane.TryGetValue((D.Warehouses[w].Id,D.Customers[c]),out var x)?x:null;

    // columns: x[s,p,t] produce; y[s,w,p,t] ship; z[a,b,p,t] transfer; d[w,c,p,t] deliver; I[w,p,t] stock; u[c,p,t] lost
    public int X(int s,int p,int t)=>(s*P+p)*T+t;
    int nX=>S*P*T;public int Y(int s,int w,int p,int t)=>nX+((s*W+w)*P+p)*T+t;
    int nY=>S*W*P*T;public int Z(int a,int b,int p,int t)=>nX+nY+((a*W+b)*P+p)*T+t;
    int nZ=>W*W*P*T;public int Dl(int w,int c,int p,int t)=>nX+nY+nZ+((w*C+c)*P+p)*T+t;
    int nD=>W*C*P*T;public int I(int w,int p,int t)=>nX+nY+nZ+nD+(w*P+p)*T+t;
    int nI=>W*P*T;public int U(int c,int p,int t)=>nX+nY+nZ+nD+nI+(c*P+p)*T+t;
    public int Columns=>nX+nY+nZ+nD+nI+C*P*T;

    public long ProdCost(int s,int p)=>HoursAt(s,p)*D.Sites[s].CostPerHour+D.Products[p].MaterialCost;

    public SparseModel Build()
    {
        var b=new SparseBuilder("multisite",false);
        for(int s=0;s<S;s++)for(int p=0;p<P;p++)for(int t=0;t<T;t++)b.AddColumn(0,HoursAt(s,p)>0?null:0,true,ProdCost(s,p));
        for(int s=0;s<S;s++)for(int w=0;w<W;w++)for(int p=0;p<P;p++)for(int t=0;t<T;t++)b.AddColumn(0,ShipCost(s,w) is null?0:null,true,ShipCost(s,w)??0);
        for(int a=0;a<W;a++)for(int c=0;c<W;c++)for(int p=0;p<P;p++)for(int t=0;t<T;t++)b.AddColumn(0,TransferCost(a,c) is null||t==T-1?0:null,true,TransferCost(a,c)??0);
        for(int w=0;w<W;w++)for(int c=0;c<C;c++)for(int p=0;p<P;p++)for(int t=0;t<T;t++)b.AddColumn(0,DeliverCost(w,c) is null?0:null,true,(DeliverCost(w,c)??0)-D.Products[p].Revenue);
        for(int w=0;w<W;w++)for(int p=0;p<P;p++)for(int t=0;t<T;t++)b.AddColumn(0,null,true,D.Warehouses[w].Holding);
        for(int c=0;c<C;c++)for(int p=0;p<P;p++)for(int t=0;t<T;t++)b.AddColumn(0,null,true,D.Products[p].LostSalePenalty);
        var cols=new List<int>();var vals=new List<long>();
        void Add(int col,long v){cols.Add(col);vals.Add(v);}
        void Row(long? lo,long? hi){b.AddRow(cols.ToArray(),vals.ToArray(),lo is {} l?Q.Of(l):null,hi is {} h?Q.Of(h):null);cols.Clear();vals.Clear();}
        for(int s=0;s<S;s++)for(int t=0;t<T;t++){for(int p=0;p<P;p++)if(HoursAt(s,p)>0)Add(X(s,p,t),HoursAt(s,p));if(cols.Count>0)Row(null,D.Sites[s].Hours[t]);}   // site capacity (0 = outage)
        for(int s=0;s<S;s++)for(int p=0;p<P;p++)for(int t=0;t<T;t++){Add(X(s,p,t),1);for(int w=0;w<W;w++)Add(Y(s,w,p,t),-1);Row(0,0);}                     // no plant stock: all shipped
        for(int w=0;w<W;w++)for(int p=0;p<P;p++)for(int t=0;t<T;t++)
        {   // I_t = I_{t-1} + shipments_t + transfers in (sent t-1) - transfers out_t - deliveries_t
            Add(I(w,p,t),1);if(t>0)Add(I(w,p,t-1),-1);
            for(int s=0;s<S;s++)Add(Y(s,w,p,t),-1);
            if(t>0)for(int a=0;a<W;a++)if(a!=w)Add(Z(a,w,p,t-1),-1);
            for(int c2=0;c2<W;c2++)if(c2!=w)Add(Z(w,c2,p,t),1);
            for(int c=0;c<C;c++)Add(Dl(w,c,p,t),1);
            var init=t==0?D.Warehouses[w].InitialStock.GetValueOrDefault(D.Products[p].Id):0;Row(init,init);
        }
        for(int w=0;w<W;w++)for(int t=0;t<T;t++){for(int p=0;p<P;p++)Add(I(w,p,t),1);Row(null,D.Warehouses[w].Capacity);}
        for(int c=0;c<C;c++)for(int p=0;p<P;p++)for(int t=0;t<T;t++){for(int w=0;w<W;w++)Add(Dl(w,c,p,t),1);Add(U(c,p,t),1);var q=Dem(c,p,t);Row(q,q);}
        for(int t=0;t<T;t++)
        {   // shared fleet: every movement this period
            for(int s=0;s<S;s++)for(int w=0;w<W;w++)if(ShipCost(s,w) is not null)for(int p=0;p<P;p++)Add(Y(s,w,p,t),1);
            for(int a=0;a<W;a++)for(int c2=0;c2<W;c2++)if(TransferCost(a,c2) is not null)for(int p=0;p<P;p++)Add(Z(a,c2,p,t),1);
            for(int w=0;w<W;w++)for(int c=0;c<C;c++)if(DeliverCost(w,c) is not null)for(int p=0;p<P;p++)Add(Dl(w,c,p,t),1);
            if(cols.Count>0)Row(null,D.Fleet[t]);
        }
        for(int s=0;s<S;s++){for(int p=0;p<P;p++)for(int t=0;t<T;t++)if(HoursAt(s,p)>0)Add(X(s,p,t),ProdCost(s,p));if(cols.Count>0)Row(null,D.Sites[s].Budget);}  // per-plant budget
        for(int s=0;s<S;s++)for(int p=0;p<P;p++)for(int t=0;t<T;t++)if(HoursAt(s,p)>0)Add(X(s,p,t),ProdCost(s,p));if(cols.Count>0)Row(null,D.CentralBudget);       // central budget
        return b.Build();
    }

    /// <summary>Local optimisation baseline (each site and warehouse decides alone, no transfers): every customer is served
    /// from its cheapest warehouse; every warehouse orders from its cheapest eligible site with capacity and budget left.</summary>
    public long[] LocalRule()
    {
        var v=new long[Columns];var hours=D.Sites.Select(s=>s.Hours.ToArray()).ToArray();var budget=D.Sites.Select(s=>s.Budget).ToArray();long central=D.CentralBudget;
        var fleet=D.Fleet.ToArray();var stock=new long[W,P];for(int w=0;w<W;w++)for(int p=0;p<P;p++)stock[w,p]=D.Warehouses[w].InitialStock.GetValueOrDefault(D.Products[p].Id);
        for(int t=0;t<T;t++)
        {
            for(int c=0;c<C;c++)for(int p=0;p<P;p++)
            {
                long need=Dem(c,p,t);
                var w=Enumerable.Range(0,W).Where(x=>DeliverCost(x,c) is not null).OrderBy(x=>DeliverCost(x,c)).Cast<int?>().FirstOrDefault();
                if(w is not {} ww||need==0){v[U(c,p,t)]+=need;continue;}
                long fromStock=Math.Min(need,Math.Min(stock[ww,p],fleet[t]));stock[ww,p]-=fromStock;fleet[t]-=fromStock;v[Dl(ww,c,p,t)]+=fromStock;need-=fromStock;
                foreach(var s in Enumerable.Range(0,S).Where(s=>HoursAt(s,p)>0&&ShipCost(s,ww) is not null).OrderBy(s=>ProdCost(s,p)+ShipCost(s,ww)))
                {
                    if(need==0)break;
                    long q=Math.Min(need,Math.Min(hours[s][t]/HoursAt(s,p),Math.Min(budget[s]/ProdCost(s,p),central/ProdCost(s,p))));
                    q=Math.Min(q,fleet[t]/2);if(q<=0)continue;
                    hours[s][t]-=q*HoursAt(s,p);budget[s]-=q*ProdCost(s,p);central-=q*ProdCost(s,p);fleet[t]-=2*q;
                    v[X(s,p,t)]+=q;v[Y(s,ww,p,t)]+=q;v[Dl(ww,c,p,t)]+=q;need-=q;
                }
                v[U(c,p,t)]+=need;
            }
            for(int w=0;w<W;w++)for(int p=0;p<P;p++)v[I(w,p,t)]=stock[w,p];
        }
        // warehouse capacity: the rule never adds stock, so initial stock is the only content (validated by the verifier)
        return v;
    }
}

/// <summary>Independent verifier, written from the request data (not from the model rows): non-negativity, eligibility,
/// lanes, outages and capacities, plant flow, warehouse balances and capacities, deliveries ≤ demand with lost sales,
/// fleet, plant and central budgets; recomputes the objective and the cost of every plant.</summary>
public static class MultiSiteVerifier
{
    public sealed record Result(bool Valid,long Objective,IReadOnlyDictionary<string,long> SiteCost,string Detail);
    public static Result Check(MultiSite m,long[] x)
    {
        var d=m.D;
        Result Bad(string why)=>new(false,0,new Dictionary<string,long>(),why);
        if(x.Length!=m.Columns)return Bad("shape");
        if(x.Any(v=>v<0))return Bad("negative quantity");
        for(int w=0;w<m.W;w++)for(int p=0;p<m.P;p++)for(int t=0;t<m.T;t++)if(x[m.Z(w,w,p,t)]!=0)return Bad($"{d.Warehouses[w].Id}: transfer to itself");   // every column has a meaning
        long obj=0;var siteCost=new Dictionary<string,long>(StringComparer.Ordinal);long central=0;
        for(int s=0;s<m.S;s++)
        {
            long spent=0;
            for(int t=0;t<m.T;t++)
            {
                long h=0;
                for(int p=0;p<m.P;p++)
                {
                    var q=x[m.X(s,p,t)];if(q>0&&m.HoursAt(s,p)==0)return Bad($"{d.Sites[s].Id} cannot make {d.Products[p].Id}");
                    h+=q*m.HoursAt(s,p);spent+=q*m.ProdCost(s,p);
                    long shipped=0;for(int w=0;w<m.W;w++){var y=x[m.Y(s,w,p,t)];if(y>0&&m.ShipCost(s,w) is null)return Bad($"no lane {d.Sites[s].Id}->{d.Warehouses[w].Id}");shipped+=y;obj+=y*(m.ShipCost(s,w)??0);}
                    if(shipped!=q)return Bad($"{d.Sites[s].Id} period {t}: produced {q} {d.Products[p].Id} but shipped {shipped}");
                }
                if(h>d.Sites[s].Hours[t])return Bad($"{d.Sites[s].Id} period {t}: {h} hours > {d.Sites[s].Hours[t]}"+(d.Sites[s].Hours[t]==0?" (outage)":""));
            }
            if(spent>d.Sites[s].Budget)return Bad($"{d.Sites[s].Id}: production cost {spent} > budget {d.Sites[s].Budget}");
            siteCost[d.Sites[s].Id]=spent;obj+=spent;central+=spent;
        }
        if(central>d.CentralBudget)return Bad($"central budget {d.CentralBudget} exceeded ({central})");
        for(int t=0;t<m.T;t++)
        {
            long moves=0;
            for(int w=0;w<m.W;w++)
            {
                long content=0;
                for(int p=0;p<m.P;p++)
                {
                    long prev=t==0?d.Warehouses[w].InitialStock.GetValueOrDefault(d.Products[p].Id):x[m.I(w,p,t-1)];
                    long inflow=0,outflow=0;
                    for(int s=0;s<m.S;s++){var y=x[m.Y(s,w,p,t)];inflow+=y;moves+=y;}
                    for(int a=0;a<m.W;a++)if(a!=w)
                    {
                        if(t>0)inflow+=x[m.Z(a,w,p,t-1)];
                        var z=x[m.Z(w,a,p,t)];if(z>0&&(m.TransferCost(w,a) is null||t==m.T-1))return Bad($"transfer {d.Warehouses[w].Id}->{d.Warehouses[a].Id} not allowed in period {t}");
                        outflow+=z;moves+=z;obj+=z*(m.TransferCost(w,a)??0);
                    }
                    for(int c=0;c<m.C;c++){var q=x[m.Dl(w,c,p,t)];if(q>0&&m.DeliverCost(w,c) is null)return Bad($"no lane {d.Warehouses[w].Id}->{d.Customers[c]}");outflow+=q;moves+=q;obj+=q*((m.DeliverCost(w,c)??0)-d.Products[p].Revenue);}
                    var stock=prev+inflow-outflow;
                    if(stock<0)return Bad($"{d.Warehouses[w].Id} {d.Products[p].Id} period {t}: negative stock");
                    if(x[m.I(w,p,t)]!=stock)return Bad($"{d.Warehouses[w].Id} {d.Products[p].Id} period {t}: stock {x[m.I(w,p,t)]} but flows give {stock}");
                    content+=stock;obj+=stock*d.Warehouses[w].Holding;
                }
                if(content>d.Warehouses[w].Capacity)return Bad($"{d.Warehouses[w].Id} period {t}: {content} units > capacity {d.Warehouses[w].Capacity}");
            }
            if(moves>d.Fleet[t])return Bad($"period {t}: {moves} unit movements > fleet {d.Fleet[t]}");
            for(int c=0;c<m.C;c++)for(int p=0;p<m.P;p++)
            {
                long del=0;for(int w=0;w<m.W;w++)del+=x[m.Dl(w,c,p,t)];
                var dem=m.Dem(c,p,t);
                if(del+x[m.U(c,p,t)]!=dem)return Bad($"{d.Customers[c]} {d.Products[p].Id} period {t}: delivered {del} + lost {x[m.U(c,p,t)]} != demand {dem}");
                obj+=x[m.U(c,p,t)]*d.Products[p].LostSalePenalty;
            }
        }
        return new(true,obj,siteCost,"ok");
    }
}

/// <summary>Engine handler for the multi-site family.</summary>
public sealed class MultiSiteHandler:IRecoverableHandler
{
    public string Family=>"multisite";
    static MultiSite? Load(JsonElement data,List<string> err)
    {
        MultiSiteData? d;try{d=data.Deserialize<MultiSiteData>(Json.Options);}catch(JsonException ex){err.Add(ex.Message);return null;}
        if(d is null||d.Periods is <1 or >52)err.Add("periods 1..52");
        else
        {
            if(d.Sites is not {Count:>=1 and <=50}||d.Warehouses is not {Count:>=1 and <=50}||d.Products is not {Count:>=1 and <=200}||d.Customers is not {Count:>=1 and <=500})err.Add("1..50 sites, 1..50 warehouses, 1..200 products, 1..500 customers");
            else
            {
                var all=d.Sites.Select(s=>s.Id).Concat(d.Warehouses.Select(w=>w.Id)).Concat(d.Customers).ToList();
                if(all.Distinct(StringComparer.Ordinal).Count()!=all.Count)err.Add("site, warehouse and customer ids must be unique");
                if(d.Products.Select(p=>p.Id).Distinct(StringComparer.Ordinal).Count()!=d.Products.Count)err.Add("duplicate product id");
                foreach(var s in d.Sites)if(s.Hours is null||s.Hours.Count!=d.Periods||s.Hours.Any(h=>h is <0 or >1_000_000)||s.CostPerHour is <0 or >1_000_000||s.Budget is <0 or >1_000_000_000_000)err.Add($"site {s.Id}: hours per period 0..1e6, cost/hour 0..1e6, budget >= 0");
                foreach(var w in d.Warehouses)if(w.Capacity is <0 or >1_000_000_000||w.Holding is <0 or >1_000_000||w.InitialStock is null||w.InitialStock.Any(kv=>kv.Value<0||!d.Products.Any(p=>p.Id==kv.Key)))err.Add($"warehouse {w.Id}: capacity/holding >= 0, initial stock of known products >= 0");
                foreach(var p in d.Products)if(p.HoursAt is null||p.HoursAt.Any(kv=>kv.Value<0||!d.Sites.Any(s=>s.Id==kv.Key))||p.MaterialCost<0||p.Revenue<0||p.LostSalePenalty<0)err.Add($"product {p.Id}: hours at known sites >= 0, costs >= 0");
                foreach(var l in d.Lanes??[])if(l.CostPerUnit<0||!all.Contains(l.From)||!all.Contains(l.To))err.Add($"lane {l.From}->{l.To}: unknown end or negative cost");
                if(d.Lanes is not null&&d.Lanes.GroupBy(l=>(l.From,l.To)).Any(g=>g.Count()>1))err.Add("duplicate lane (contradictory costs)");
                foreach(var q in d.Demand??[])if(q.Quantity is <0 or >1_000_000_000||q.Period<0||q.Period>=d.Periods||!d.Customers.Contains(q.Customer)||!d.Products.Any(p=>p.Id==q.Product))err.Add($"demand {q.Customer}/{q.Product}/{q.Period}: unknown reference or out of range");
                if(d.Demand is not null&&d.Demand.GroupBy(q=>(q.Customer,q.Product,q.Period)).Any(g=>g.Count()>1))err.Add("duplicate demand rows (contradictory)");
                if(d.Fleet is null||d.Fleet.Count!=d.Periods||d.Fleet.Any(f=>f<0))err.Add("fleet: one capacity >= 0 per period");
                if(d.CentralBudget<0)err.Add("central budget >= 0");
            }
        }
        return err.Count>0?null:new MultiSite(d!);
    }
    public FamilyRun Run(JsonElement data,EnginePolicy pol,WowDi.Research.Families.Selector sel,Action<string,string> artifact,ref Timer t)
    {
        var err=new List<string>();var m=Load(data,err);t.Validate=t.Lap();if(m is null)return FamilyRun.Rejected(err);
        t.Select=t.Lap();var model=m.Build();t.Build=t.Lap();
        var rule=m.LocalRule();var rv=MultiSiteVerifier.Check(m,rule);if(rv.Valid)Incumbent.Offer("local rule (sites decide alone)",rv.Objective,PlanJson.Of(new{columns=rule}));
        var mip=HighsBridge.Solve(model,false,pol.BudgetSeconds,Math.Min(2,pol.Cores),interruptAt:pol.BudgetSeconds,start:rv.Valid&&SparseVerifier.Check(model,rule,1).ExactFeasible?rule:null,
            onIncumbent:Incumbent.Active?(o,x)=>Incumbent.Offer("MIP incumbent",(long)Math.Floor(o),PlanJson.Of(new{columns=x.Select(v=>(long)Math.Round(v)).ToArray()})):null);
        t.Solve=t.Lap();
        var cands=new List<(string,long[])>();if(mip.X is {} mx)cands.Add(("company-wide MIP (HiGHS)",mx.Select(v=>(long)Math.Round(v)).ToArray()));cands.Add(("local rule (sites decide alone)",rule));
        (string Name,long[] Plan,MultiSiteVerifier.Result R)? best=null;
        foreach(var (n,p) in cands)
        {
            var r=MultiSiteVerifier.Check(m,p);
            if(r.Valid&&SparseVerifier.Check(model,p,1).ExactFeasible&&(best is null||r.Objective<best.Value.R.Objective))best=(n,p,r);   // both checks: verifier and exact model
        }
        t.Verify=t.Lap();
        if(best is null)return new(true,[],false,"multisite",false,false,0,null,null,null,null,"no candidate passed the independent verifier");
        long? bound=null;string? method=null;
        var lp=HighsBridge.Solve(model,true,pol.BudgetSeconds,Math.Min(2,pol.Cores));
        if(lp.RowDual is {} y&&SafeBound.Cleaned(model,y).Bound is {} b){bound=(long)b.Ceiling();method="safe bound on LP duals";Incumbent.OfferBound(method,bound.Value,null);}
        t.Bound=t.Lap();
        artifact("plan.json",JsonSerializer.Serialize(new{best.Value.Name,siteCost=best.Value.R.SiteCost,ruleSiteCost=rv.Valid?rv.SiteCost:null,columns=best.Value.Plan},Json.Options));
        return new(true,[],false,best.Value.Name,true,true,best.Value.R.Objective,bound,method,$"{m.S} sites, {m.W} warehouses, {m.P} products, {m.C} customers, {m.T} periods",null,
            "cost per site: "+string.Join(", ",best.Value.R.SiteCost.Select(kv=>kv.Key+"="+kv.Value))){Candidate=PlanJson.Of(new{columns=best.Value.Plan})};
    }
    public FamilyRun RunFallback(JsonElement data,EnginePolicy pol,Action<string,string> artifact,ref Timer t)
    {
        var err=new List<string>();var m=Load(data,err);t.Validate=t.Lap();if(m is null)return FamilyRun.Rejected(err);
        var rule=m.LocalRule();var r=MultiSiteVerifier.Check(m,rule);t.Verify=t.Lap();
        if(!r.Valid)return new(true,[],false,"local rule",false,false,0,null,null,null,null,"the local rule plan is not valid: "+r.Detail);
        return new(true,[],false,"local rule (sites decide alone)",true,true,r.Objective,null,null,"",null,"fallback"){Candidate=PlanJson.Of(new{columns=rule})};
    }
    public PlanCheck CheckPlan(JsonElement data,JsonElement plan)=>PlanJson.Guard(()=>
    {
        var m=Load(data,[]);if(m is null)return new(false,0,"data rejected");var x=PlanJson.Get<long[]>(plan,"columns");
        var r=MultiSiteVerifier.Check(m,x);if(!r.Valid)return new(false,0,r.Detail);
        return SparseVerifier.Check(m.Build(),x,1).ExactFeasible?new(true,r.Objective,"independent verifier and exact model agree"):new(false,0,"model check failed");
    });
    public bool CheckBound(JsonElement data,string method,long value,JsonElement? cert)
    {
        if(method!="safe bound on LP duals")return false;var m=Load(data,[]);if(m is null)return false;var model=m.Build();
        var lp=HighsBridge.Solve(model,true,60,1);return lp.RowDual is {} y&&SafeBound.Cleaned(model,y).Bound is {} b&&value<=(long)b.Ceiling();
    }

    /// <summary>Seeded synthetic company (no real data): sites with different costs, warehouses, lanes, optional outage.</summary>
    public static MultiSiteData Generate(int seed,int sites=3,int warehouses=2,int products=4,int customers=6,int periods=4,int? outageSite=null)
    {
        var r=new Random(seed);
        var S=Enumerable.Range(0,sites).Select(i=>new MsSite($"S{i}",Enumerable.Range(0,periods).Select(t=>outageSite==i&&t>=periods/2?0L:400L+r.Next(400)).ToList(),20+r.Next(30),1_000_000)).ToList();
        var P=Enumerable.Range(0,products).Select(i=>new MsProduct($"P{i}",S.Where(_=>r.Next(4)!=0).ToDictionary(s=>s.Id,_=>(long)(1+r.Next(4))),10+r.Next(20),200+r.Next(150),100+r.Next(100))).ToList();
        foreach(var (p,i) in P.Select((p,i)=>(p,i)).ToList())if(p.HoursAt.Count==0)P[i]=p with{HoursAt=new Dictionary<string,long>{[S[0].Id]=2}};
        var W=Enumerable.Range(0,warehouses).Select(i=>new MsWarehouse($"W{i}",2000+r.Next(2000),1+r.Next(3),P.ToDictionary(p=>p.Id,_=>(long)r.Next(20)))).ToList();
        var Cs=Enumerable.Range(0,customers).Select(i=>$"C{i}").ToList();
        var lanes=new List<MsLane>();
        foreach(var s in S)foreach(var w in W)lanes.Add(new(s.Id,w.Id,2+r.Next(10)));
        foreach(var a in W)foreach(var b in W)if(a!=b)lanes.Add(new(a.Id,b.Id,3+r.Next(6)));
        foreach(var w in W)foreach(var c in Cs)if(r.Next(3)!=0)lanes.Add(new(w.Id,c,2+r.Next(15)));
        foreach(var c in Cs)if(!lanes.Any(l=>l.To==c))lanes.Add(new(W[0].Id,c,10));
        var dem=new List<MsDemand>();foreach(var c in Cs)foreach(var p in P)for(int t=0;t<periods;t++)if(r.Next(3)!=0)dem.Add(new(c,p.Id,t,10+r.Next(60)));
        return new(periods,S,W,P,Cs,lanes,dem,Enumerable.Range(0,periods).Select(_=>3000L+r.Next(2000)).ToList(),3_000_000);
    }
}
