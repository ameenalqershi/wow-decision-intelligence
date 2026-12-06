using System.Text.Json;
using WowDi.Research.Decomposition;
using WowDi.Research.Families;

namespace WowDi.Research.Engine;

/// <summary>Synthetic sector presets for the factory family (phase 8). Each preset changes what characterises the sector,
/// not just the numbers: food (short shelf life, high service penalty), pharma (shelf life + whole batches + very high
/// penalty), metals (energy-intensive, tight peak power, expensive energy), furniture (labour-bound: few regular hours, more
/// overtime), textiles (strongly seasonal demand), plastics (expensive, long setups). Distribution, wholesale and
/// multi-site companies are covered by the vrptw and multisite families.</summary>
public static class Sectors
{
    public static readonly string[] Names=["food","pharma","metals","furniture","textiles","plastics"];

    public static FactoryData Make(string sector,int products,int seed,int periods=12)
    {
        var g=PlantV2.Generate(products,periods,seed,"base",true);var fd=FactoryIntake.FromPlant(g);var r=new Random(seed*13+sector.Length);
        long AvgDemand(string pid)=>Math.Max(1,fd.Demand.Where(d=>d.Product==pid).Sum(d=>d.Quantity)/periods);
        switch(sector)
        {
            case "food":
                fd=fd with{Products=fd.Products.Select(p=>p with{ShelfLife=2+r.Next(2),Goodwill=p.Goodwill*2}).ToList()};break;
            case "pharma":
                fd=fd with{Products=fd.Products.Select(p=>p with{ShelfLife=6,BatchSize=Math.Max(5,AvgDemand(p.Id)/2),Goodwill=p.Goodwill*3}).ToList()};break;
            case "metals":
                fd=fd with{EnergyCap=fd.EnergyCap.Select(v=>v*7/10).ToList(),EnergyPrice=fd.EnergyPrice.Select(v=>v*3).ToList(),Products=fd.Products.Select(p=>p with{Kwh=p.Kwh*2}).ToList()};break;
            case "furniture":
                fd=fd with{RegularHours=fd.RegularHours.Select(v=>v*7/10).ToList(),Overtime=fd.Overtime with{MaxShifts=fd.Overtime.MaxShifts*2+2}};break;
            case "textiles":
                fd=fd with{Demand=fd.Demand.Select(d=>d with{Quantity=(long)Math.Round(d.Quantity*(1+0.6*Math.Sin(2*Math.PI*d.Period/periods)))}).ToList()};break;
            case "plastics":
                fd=fd with{Products=fd.Products.Select(p=>p with{SetupCost=p.SetupCost*4+50,SetupHours=p.SetupHours*2+1}).ToList()};break;
            default:throw new ArgumentException(sector);
        }
        return fd;
    }

    public sealed record Row(string Sector,int Products,int Seed,string Verdict,long? Objective,long? Bound,double? GapPercent,long? RuleObjective,string RuleStatus,string? Strategy,bool SectorRulesHold,double Seconds);

    public static Row Run(StandaloneEngine e,string sector,int products,int seed,double budget)
    {
        var fd=Make(sector,products,seed);var el=JsonSerializer.SerializeToElement(fd,Json.Options);
        var req=new DecisionRequest("wowdi.engine.request/1",$"{sector}-{products}-{seed}","factory",new(RequiredEvidence.ExactFeasible,budget,1,2048),el,Manifests.Synthetic("factory",el));
        var sw=System.Diagnostics.Stopwatch.StartNew();
        var res=e.Precheck(JsonSerializer.SerializeToUtf8Bytes(req,Json.Options),out var pre);
        if(res is not null)return new(sector,products,seed,"InputRejected: "+string.Join("; ",res.Rejections),null,null,null,null,"",null,false,0);
        var (run,times)=e.Execute(pre!,false,(_,_)=>{});
        var (g,f,_,_)=FactoryIntake.Admit(el);var m0=g!.BuildModel();
        var rule=g.WithDeviations(g.Baseline("siloed"));var rc=WowDi.Research.Sparse.SparseVerifier.Check(m0,rule,1);var rs=FactoryKpi.SectorViolation(f!,g,rule);
        bool ok=true;
        if(run.Found&&run.ExactValid)ok=FactoryKpi.SectorViolation(f!,g,run.Candidate!.Value.GetProperty("columns").Deserialize<long[]>()!) is null;
        var v=run.OutOfScope?"OutOfScope":!run.Found?"NoSolution":!run.ExactValid?"Invalid":run.Bound is {} b?(b==run.Objective?"ProvenOptimal":"CertifiedGap"):"ExactFeasible";
        double? gap=run.Found&&run.Bound is {} bb&&run.Objective!=0?100.0*(run.Objective-bb)/Math.Abs(run.Objective):null;
        return new(sector,products,seed,v,run.Found?run.Objective:null,run.Bound,gap,rc.ExactFeasible&&rs is null?(long)rc.Objective.Floor():null,
            !rc.ExactFeasible?"rule plan infeasible":rs is not null?"rule plan breaks the sector rule: "+rs:"ok",run.Strategy,ok,Math.Round(sw.Elapsed.TotalSeconds,1));
    }
}
