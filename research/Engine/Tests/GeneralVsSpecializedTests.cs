using System.Diagnostics;
using System.Text.Json;
using ScaleBench;
using WowDi.Research.Decomposition;
using WowDi.Research.Engine.General;
using WowDi.Research.Sparse;
using Xunit;

namespace WowDi.Research.Engine.Tests;

/// <summary>Phase 9: the same business problem (capacitated lot sizing with setup times) written ONLY as data for the
/// general engine, compared with the specialised family (its hand-built sparse model and its Lagrangian method).</summary>
public sealed class GeneralVsSpecializedTests
{
    static JsonElement J(object v)=>JsonSerializer.SerializeToElement(v);
    static ParamSpec P(string[] over,string unit,object values)=>new(over,unit,J(values),new("synthetic-generator","v1","actual"));
    static long[][] Rows(long[,] a)=>Enumerable.Range(0,a.GetLength(0)).Select(i=>Enumerable.Range(0,a.GetLength(1)).Select(j=>a[i,j]).ToArray()).ToArray();

    public static ModelSpec AsData(LotSizingData d)=>new(GeneralCompiler.ContractId,"clst","SAR",
        new Dictionary<string,SetSpec>{["P"]=new(Enumerable.Range(0,d.P).Select(i=>"p"+i).ToArray()),["T"]=new(Count:d.T),["K"]=new(Enumerable.Range(0,d.R).Select(i=>"k"+i).ToArray())},
        new Dictionary<string,ParamSpec>{["dem"]=P(["P","T"],"unit",Rows(d.D)),["unitCost"]=P(["P","T"],"SAR/unit",Rows(d.Unit)),["hold"]=P(["P","T"],"SAR/unit",Rows(d.Hold)),
            ["setupCost"]=P(["P","T"],"SAR",Rows(d.Setup)),["use"]=P(["P","K"],"hour/unit",Rows(d.A)),["setupTime"]=P(["P","K"],"hour",Rows(d.B)),["cap"]=P(["K","T"],"hour",Rows(d.Cap)),
            ["big"]=P([],"unit",LotSizingData.M)},
        new Dictionary<string,VarSpec>{["make"]=new(["p in P","t in T"],"integer","unit","0","big"),["stock"]=new(["p in P","t in T"],"integer","unit"),["setup"]=new(["p in P","t in T"],"binary","1")},
        [new("start","stock[p,t] == make[p,t] - dem[p,t]",["p in P","t in T"],"t == 0"),
         new("flow","stock[p,t] == stock[p,t-1] + make[p,t] - dem[p,t]",["p in P","t in T"],"t > 0"),
         new("link","make[p,t] <= big * setup[p,t]",["p in P","t in T"]),
         new("capacity","sum(p in P) (use[p,k] * make[p,t] + setupTime[p,k] * setup[p,t]) <= cap[k,t]",["k in K","t in T"])],
        [new("cost","minimize","sum(p in P, t in T) (unitCost[p,t] * make[p,t] + hold[p,t] * stock[p,t] + setupCost[p,t] * setup[p,t])")]);

    [Fact]
    public void Same_problem_as_data_has_the_specialised_optimum()
    {
        for(int seed=1;seed<=8;seed++)
        {
            var d=LotSizingData.Generate(3,4,1,seed);
            var g=GeneralEngine.Solve(AsData(d),20);
            var s=HighsBridge.Solve(d.BuildModel(),false,20,1);
            Assert.Equal("kOptimal",s.Status);Assert.Equal("Optimal",g.Verdict);
            Assert.Equal($"{Math.Round(s.Objective!.Value)} SAR",g.ObjectiveExact);
            // the compiled model has the same size as the hand-built one
            var (cm,_)=GeneralCompiler.Compile(AsData(d));var hand=d.BuildModel();
            Assert.Equal(hand.Columns,cm!.Model.Columns);Assert.Equal(hand.Rows,cm.Model.Rows);Assert.Equal(hand.Nonzeros,cm.Model.Nonzeros);
        }
    }

    /// <summary>Equal wall budget on larger instances: the general route (compiled MIP) vs the specialised Lagrangian
    /// (certified bound + verified plan). Written to WOWDI_COMPARE_REPORT when set; asserts only validity.</summary>
    [Fact]
    public void Larger_instances_general_route_vs_specialised_method()
    {
        var rows=new List<object>();
        foreach(var (p,t,seed) in new[]{(10,8,1),(20,12,2),(40,12,3)})
        {
            var d=LotSizingData.Generate(p,t,2,seed);
            var sw=Stopwatch.StartNew();var g=GeneralEngine.Solve(AsData(d),10);var gs=sw.Elapsed.TotalSeconds;
            sw.Restart();var l=LagrangianLotSizing.Run(d,200,1);var ls=sw.Elapsed.TotalSeconds;
            var gObj=g.ObjectiveExact is {} o?long.Parse(o.Split(' ')[0]):(long?)null;
            var lb=(double)l.CertifiedBoundNumerator/l.Denominator;
            if(gObj is {} go)Assert.True(go>=Math.Floor(lb)-1e-9,"a verified plan below a certified bound");
            rows.Add(new{products=p,periods=t,general=new{verdict=g.Verdict,objective=gObj,seconds=gs,gapVsCertified=gObj is {} x?(x-lb)/x:(double?)null},
                specialised=new{upper=l.UpperBound,certifiedBound=lb,gap=(l.UpperBound-lb)/l.UpperBound,seconds=ls,certificate=l.CertificateValid}});
        }
        if(Environment.GetEnvironmentVariable("WOWDI_COMPARE_REPORT") is {Length:>0} path)File.WriteAllText(path,JsonSerializer.Serialize(rows,new JsonSerializerOptions{WriteIndented=true}));
    }
}
