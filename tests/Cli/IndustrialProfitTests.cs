using WowDi.IndustrialPlanning;
using WowDi.Research.Sparse;
using Xunit;
namespace WowDi.Cli.Tests;
public sealed class IndustrialProfitTests
{
    static StudyData Model(int price=5,int cost=3,int minimum=0)=>new("wowdi.industrial-planning/1","demo","profit","r1",
        [new("order","part","ea",new(2026,12,1),10,MinimumDelivery:minimum,ShortfallPenalty:1,RevenuePerUnit:price)],"USD",
        new([new("buy","purchase",new(2026,12,1),10,[new("part","ea",new(2026,12,1),1)],Costs:new(){{"raw",cost}})]));
    static IndustrialStudy Read(StudyData d)=>IndustrialStudy.Read(StudyWire.Encode(d));
    [Theory]
    [InlineData(5,3,0,10,-20,50,30,0)]
    [InlineData(2,5,0,0,10,0,0,10)]
    [InlineData(2,5,4,4,18,8,20,6)]
    public void ExactProfitAndIndependentBound(int price,int cost,int min,int delivered,int net,int revenue,int cash,int penalty)
    {
        var study=Read(Model(price,cost,min));var r=StudySolver.Solve(study,"min-net-cost");
        Assert.Equal("ProvenOptimal",r.Status);var v=StudyVerifier.Verify(study,r.Evidence!);
        Assert.Equal(Q.Of(net),v.Objective);Assert.Equal(v.Objective,v.LowerBound);
        Assert.Equal(Q.Of(-net),v.Profit);Assert.Equal(Q.Of(revenue),v.Revenue);
        Assert.Equal(Q.Of(cash),v.CashSpend);Assert.Equal(Q.Of(penalty),v.ShortfallPenalty);
        Assert.Equal(Q.Of(delivered),v.Delivered!["order"]);
        Assert.Throws<StudyException>(()=>StudyVerifier.Verify(Read(Model(price+1,cost,min)),r.Evidence!));
    }
    [Fact]
    public void MissingRevenueDoesNotBecomeZeroAndLegacyCostUnchanged()
    {
        var d=Model();var s=Read(d with{Orders=[d.Orders[0] with{RevenuePerUnit=null}]});
        var r=StudySolver.Solve(s,"min-net-cost");Assert.Equal("NeedsData",r.Status);
        Assert.Contains("orders[order].revenuePerUnit",r.Missing);
        Assert.Equal(Q.Of(10),StudySolver.Solve(s).Result!.Objective);
    }
}
