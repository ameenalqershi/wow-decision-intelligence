using System.Text.Json;
using WowDi.Research.Engine;
using Xunit;

namespace WowDi.Research.Engine.Tests;

/// <summary>Planning under uncertainty: each method's model is exact (equals exhaustive search of the production grid
/// scored by the independent evaluator); probabilities, risk attitude and intervals must come from the input.</summary>
public sealed class UncertaintyTests
{
    private static UncertainData Tiny(int seed,string method)
    {
        var r=new Random(seed);int n=1+r.Next(2);
        var prods=Enumerable.Range(0,n).Select(i=>{long c=5+r.Next(10);return new UpProduct($"P{i}",1+r.Next(2),c,c+3+r.Next(15),c/3,r.Next(6),5+r.Next(10),2+r.Next(4),10+r.Next(8));}).ToList();
        var sc=Enumerable.Range(0,3+r.Next(4)).Select(k=>new UpScenario($"s{k}",1+r.Next(3),prods.Select(p=>(long)r.Next((int)p.Low!.Value,(int)p.High!.Value+1)).ToList())).ToList();
        return new(prods,prods.Sum(p=>p.Hours*14),prods.Sum(p=>p.Cost*14),sc,sc.Sum(s=>s.Weight),method,
            method=="cvar"?0.7:null,method=="cvar"?1.5:null,method=="chance"?0.6:null);
    }
    private static double Score(UncertainData u,UncertainPlanning.Evaluation e)=>u.Method switch
    {"deterministic"=>e.Nominal,"expected" or "chance"=>e.Expected,"cvar"=>e.Expected-(u.CvarLambda??0)*e.Cvar,"robust"=>e.Worst,_=>double.NaN};

    [Theory]
    [InlineData("deterministic")][InlineData("expected")][InlineData("cvar")][InlineData("chance")][InlineData("robust")]
    public void Each_method_is_optimal_against_exhaustive_search(string method)
    {
        for(int s=0;s<25;s++)
        {
            var u=Tiny(s,method);
            double best=double.NegativeInfinity;
            var grid=u.Products.Count==1?Enumerable.Range(0,30).Select(a=>new long[]{a}):Enumerable.Range(0,30).SelectMany(a=>Enumerable.Range(0,30).Select(b=>new long[]{a,b}));
            foreach(var g in grid)
            {
                var ge=UncertainPlanning.Evaluate(u,g,u.CvarAlpha??0.9);if(!ge.Feasible)continue;
                if(method=="chance"&&ge.ServiceProb.Any(p=>p+1e-12<u.ServiceLevel))continue;
                best=Math.Max(best,Score(u,ge));
            }
            var q=UncertainPlanning.Solve(u,10);
            if(double.IsNegativeInfinity(best)){Assert.Null(q);continue;}   // no plan exists (e.g. service level beyond capacity): the model must say so too
            Assert.NotNull(q);
            var e=UncertainPlanning.Evaluate(u,q!,u.CvarAlpha??0.9);Assert.True(e.Feasible,e.Detail);
            Assert.True(Math.Abs(Score(u,e)-best)<1e-6,$"seed {s} {method}: model {Score(u,e)} vs exhaustive {best}");
            if(method=="chance")Assert.All(e.ServiceProb,p=>Assert.True(p+1e-12>=u.ServiceLevel));
        }
    }

    [Fact]
    public void Probabilities_risk_attitude_and_intervals_are_never_invented()
    {
        var e=new StandaloneEngine(Path.Combine(Path.GetTempPath(),"wowdi-unc-unused"));
        List<string> Why(UncertainData u){var el=JsonSerializer.SerializeToElement(u,Json.Options);return e.Execute(new("wowdi.engine.request/1","u","uncertain-production",new(),el),false,(_,_)=>{}).Run.Rejections;}
        var u=Tiny(1,"expected");
        Assert.Contains(Why(u with{Scenarios=null}),w=>w.Contains("no probabilities are assumed",StringComparison.Ordinal));
        Assert.Contains(Why(u with{WeightTotal=u.WeightTotal+1}),w=>w.Contains("inconsistent probabilities",StringComparison.Ordinal));
        Assert.Contains(Why(u with{Method="cvar"}),w=>w.Contains("alpha",StringComparison.Ordinal));
        Assert.Contains(Why(u with{Method="chance"}),w=>w.Contains("service level",StringComparison.Ordinal));
        Assert.Contains(Why(u with{Method="robust",Products=[u.Products[0] with{Low=null},..u.Products.Skip(1)]}),w=>w.Contains("interval",StringComparison.Ordinal));
        Assert.Contains(Why(u with{Method="guess"}),w=>w.Contains("method must be stated",StringComparison.Ordinal));
        Assert.Empty(Why(Tiny(2,"robust") with{Scenarios=null,WeightTotal=null}));   // robust needs no probabilities
    }
}
