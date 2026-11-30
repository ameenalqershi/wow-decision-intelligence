using WowDi.IndustrialPlanning;
using WowDi.Research.Sparse;
using Xunit;
namespace WowDi.Cli.Tests;
public sealed class IndustrialImpactTests
{
    static readonly DateOnly D=new(2026,12,1);
    static StudyData Model(Q? emissionLimit=null,Q? qualityLimit=null)=>new("wowdi.industrial-planning/1","demo","impact","r1",
        [new("order","part","ea",D,10,RevenuePerUnit:8)],"USD",
        new([new("dirty","purchase",D,10,[new("part","ea",D,1)],Costs:new(){{"raw",2}}),
             new("clean","purchase",D,10,[new("part","ea",D,1)],Costs:new(){{"raw",5}})],
            Metrics:[new("emissions","kgCO2e","synthetic factors",new(){{"dirty",5},{"clean",1}},emissionLimit),
                     new("quality-loss","defect-equivalent","synthetic factors",new(){{"dirty",2},{"clean",0}},qualityLimit)]));
    static IndustrialStudy Read(StudyData d)=>IndustrialStudy.Read(StudyWire.Encode(d));
    [Theory]
    [InlineData("min-cost",38)]
    [InlineData("min-net-cost",-42)]
    [InlineData("min-metric:emissions",10)]
    [InlineData("min-metric:quality-loss",0)]
    public void ExactConstrainedTradeoff(string goal,int expected)
    {
        var s=Read(Model(30,8));var r=StudySolver.Solve(s,goal);
        Assert.Equal("ProvenOptimal",r.Status);
        var v=StudyVerifier.Verify(s,r.Evidence!);
        Assert.Equal(Q.Of(expected),v.Objective);Assert.Equal(v.Objective,v.LowerBound);
        Assert.True(v.MetricTotals!["emissions"]<=30&&v.MetricTotals["quality-loss"]<=8);
        if(goal=="min-cost"||goal=="min-net-cost"){Assert.Equal(Q.Of(26),v.MetricTotals["emissions"]);Assert.Equal(Q.Of(8),v.MetricTotals["quality-loss"]);Assert.Equal(Q.Of(38),v.CashSpend);}
        else {Assert.Equal(Q.Of(50),v.CashSpend);Assert.NotNull(v.ObjectiveUnit);}
    }
    [Fact] public void ImpossibleCapAndStaleProof()
    {
        var s=Read(Model(9));var r=StudySolver.Solve(s);
        Assert.Equal("ProvenInfeasible",r.Status);Assert.Equal(r.Status,StudyVerifier.Verify(s,r.Evidence!).Status);
        var other=Read(Model(30));var p=StudySolver.Solve(other).Evidence!;
        Assert.Throws<StudyException>(()=>StudyVerifier.Verify(s,p));
    }
    [Fact] public void MissingRatesAndUnknownMetricRefused()
    {
        var d=Model();var plan=d.Planning!;
        Assert.Throws<StudyException>(()=>Read(d with{Planning=plan with{Metrics=[plan.Metrics![0] with{Rates=new(){{"dirty",5}}}]}}));
        Assert.Throws<StudyException>(()=>StudySolver.Solve(Read(d),"min-metric:absent"));
    }
}
