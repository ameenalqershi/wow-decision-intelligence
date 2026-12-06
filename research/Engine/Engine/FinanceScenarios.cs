using System.Text.Json;
using WowDi.Research.Decomposition;
using WowDi.Research.Sparse;
using WowDi.Research.Families;

namespace WowDi.Research.Engine;

/// <summary>Seeded synthetic financial scenarios on small plants (no real data): tight and loose cash, reserves above the
/// opening balance, payroll and lumpy commitments, supplier terms, slow collections, credit lines with interest, capital
/// cost of stock. Used by the tests and by the 'finance-sweep' command (thousands of scenarios).</summary>
public static class FinanceScenarios
{
    public static FactoryData Make(int seed)
    {
        var r=new Random(seed);int P=3+r.Next(4),T=4+r.Next(5);
        var g=PlantV2.Generate(P,T,seed,PlantV2.Scenarios[r.Next(PlantV2.Scenarios.Length)],r.Next(2)==0);
        var fd=FactoryIntake.FromPlant(g);
        long scale=0;for(int p=0;p<P;p++)for(int c=0;c<g.C;c++)for(int t=0;t<T;t++)scale+=g.Dem[p,c,t]*g.Revenue[p];scale=Math.Max(1000,scale/T);   // revenue per period
        long U(double lo,double hi)=>(long)(scale*(lo+(hi-lo)*r.NextDouble()));
        var opening=U(0,3);var reserve=r.Next(5)==0?opening+U(0,0.5):(long)(opening*r.NextDouble());
        long[] Lumpy(double p,double lo,double hi)=>Enumerable.Range(0,T).Select(_=>r.NextDouble()<p?U(lo,hi):0).ToArray();
        var fin=new FinanceRow(opening,reserve,r.Next(3),r.Next(4),
            Enumerable.Range(0,T).Select(_=>U(0,0.3)).ToList(),Enumerable.Range(0,T).Select(_=>U(0,0.15)).ToList(),Lumpy(0.2,0.2,1.2).ToList(),
            Enumerable.Range(0,T).Select(t=>t<2&&r.Next(2)==0?U(0,0.6):0).ToList(),Enumerable.Range(0,T).Select(t=>t<2&&r.Next(2)==0?U(0,0.6):0).ToList(),
            r.Next(3)==0?0:U(0,1.5),r.Next(0,300),r.Next(0,50),r.Next(2)==0?"end-of-period":"outflows-first");
        return fd with{Finance=fin,Sources=new Dictionary<string,string>(fd.Sources){["finance"]="synthetic finance scenario "+seed}};
    }

    public static DecisionRequest Request(FactoryData fd,string id,double budget=2)
    {
        var el=JsonSerializer.SerializeToElement(fd,Json.Options);
        return new("wowdi.engine.request/1",id,"factory",new(RequiredEvidence.ExactFeasible,budget,1,1024),el,Manifests.Synthetic("factory",el));
    }

    public sealed record Outcome(int Seed,string Verdict,string? Strategy,bool RulePlanLiquid,bool DoMinimumLiquid,bool Certificate,List<string> Violations,double Ms);

    /// <summary>Runs the factory handler on a scenario and checks the phase-8 invariants independently.</summary>
    public static Outcome Run(StandaloneEngine engine,int seed,double budget=1)
    {
        var fd=Make(seed);var req=Request(fd,"fin"+seed,budget);var v=new List<string>();var sw=System.Diagnostics.Stopwatch.StartNew();
        if(engine.Precheck(JsonSerializer.SerializeToUtf8Bytes(req,Json.Options),out var pre) is {} rej)return new(seed,"InputRejected:"+string.Join("; ",rej.Rejections),null,false,false,false,["scenario rejected by intake"],0);
        var (run,_)=engine.Execute(pre!,false,(_,_)=>{});
        var (g,f,_,_)=FactoryIntake.Admit(req.Data);var m0=g!.BuildModel();
        bool Liquid(long[] x)=>SparseVerifier.Check(m0,x,1).ExactFeasible&&Liquidity.Check(f!,g,x).Ok;
        var rule=g.WithDeviations(g.Baseline("siloed"));var dm=Liquidity.DoMinimum(g);var cert=Liquidity.ObligationBound(f!);
        string verdict;
        if(run.Found&&run.ExactValid)
        {
            verdict="Plan";var x=run.Candidate!.Value.GetProperty("columns").Deserialize<long[]>()!;
            var tr=Liquidity.Check(f!,g,x);
            if(!tr.Ok)v.Add("accepted plan breaks liquidity: "+tr.Detail);
            if(tr.Balance.Any(b=>b<f!.Finance!.Reserve))v.Add("a period below the reserve");
            if(cert is not null)v.Add("a plan was accepted although infeasibility is certified");
        }
        else if(run.ProvenInfeasible){verdict="ProvenInfeasible";if(cert is null)v.Add("infeasibility claimed without a valid certificate");if(Liquid(dm)||Liquid(rule))v.Add("certificate contradicted by a liquid plan");}
        else
        {
            verdict="NoSolution";
            if(Liquid(dm))v.Add("abstained although the do-minimum plan is liquid");
            if(!run.Detail.Contains("management",StringComparison.Ordinal)&&!run.Detail.Contains("no candidate",StringComparison.Ordinal))v.Add("abstention without explanation");
        }
        return new(seed,verdict,run.Strategy,Liquid(rule),Liquid(dm),cert is not null,v,Math.Round(sw.Elapsed.TotalMilliseconds,1));
    }
}
