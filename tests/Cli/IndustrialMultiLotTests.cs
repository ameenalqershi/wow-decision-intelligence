using WowDi.IndustrialPlanning;
using WowDi.Research.Sparse;
using Xunit;
namespace WowDi.Cli.Tests;
public sealed class IndustrialMultiLotTests
{
    static readonly DateOnly D=new(2026,12,1);
    static StudyData Model()=>new("wowdi.industrial-planning/1","demo","multi-lot","r1",
        [new("O1","part","ea",D,5,EligibleLots:["A","B"]),new("O2","part","ea",D,3,EligibleLots:["A"])],"USD",
        new([new("buy-A","purchase",D,4,[new("part","ea",D,1,Lot:"A")],Costs:new(){{"raw",1}}),
             new("buy-B","purchase",D,5,[new("part","ea",D,1,Lot:"B")],Costs:new(){{"raw",3}})]),
        Lots:[new("A","part","ea",D,D),new("B","part","ea",D,D)],TraceLots:true);
    static IndustrialStudy Read(StudyData d)=>IndustrialStudy.Read(StudyWire.Encode(d));
    [Fact] public void ExactSplitAndCompetingOrders()
    {
        var s=Read(Model());var r=StudySolver.Solve(s);
        Assert.Equal("ProvenOptimal",r.Status);Assert.Equal(Q.Of(16),r.Result!.Objective);Assert.Equal(r.Result.Objective,r.Result.LowerBound);
        var t=StudyReport.Build(s,r.Evidence!).Trace!;
        Assert.Equal(Q.One,t.Deliveries.Single(x=>x.Order=="O1"&&x.Lot=="A").Quantity);
        Assert.Equal(Q.Of(4),t.Deliveries.Single(x=>x.Order=="O1"&&x.Lot=="B").Quantity);
        Assert.Equal(Q.Of(3),t.Deliveries.Single(x=>x.Order=="O2").Quantity);
        var bad=new Dictionary<string,Q>(r.Evidence!.Decisions){["allocation|O2|B"]=1};
        Assert.Throws<StudyException>(()=>StudyVerifier.Verify(s,r.Evidence with{Decisions=bad}));
        bad=new(r.Evidence.Decisions){["allocation|O1|A"]=2};
        Assert.Throws<StudyException>(()=>StudyVerifier.Verify(s,r.Evidence with{Decisions=bad}));
    }
    [Fact] public void StockShortageAndSoftDelivery()
    {
        var d=Model();var p=d.Planning!;d=d with{Planning=p with{Activities=[p.Activities[0] with{Maximum=2},p.Activities[1]]}};
        Assert.Equal("ProvenInfeasible",StudySolver.Solve(Read(d)).Status);
        d=d with{Orders=[d.Orders[0],d.Orders[1] with{MinimumDelivery=2,ShortfallPenalty=10}]};
        var s=Read(d);var r=StudySolver.Solve(s);Assert.Equal("ProvenOptimal",r.Status);
        Assert.Equal(Q.Of(2),r.Result!.Delivered!["O2"]);Assert.Equal(Q.Of(27),r.Result.Objective);
        Assert.Equal(Q.Of(7),StudyReport.Build(s,r.Evidence!).Trace!.Deliveries.Aggregate(Q.Zero,(a,x)=>a+x.Quantity));
    }
    [Fact] public void AdmissionRejectsAmbiguousExpiredForeignAndDuplicateLots()
    {
        var d=Model();var a=d.Orders[0];
        foreach(var o in new[]{a with{Lot="A"},a with{EligibleLots=[]},a with{EligibleLots=["A","A"]},a with{EligibleLots=["unknown"]},a with{Day=D.AddDays(1)}})
            Assert.Throws<StudyException>(()=>Read(d with{Orders=[o,d.Orders[1]]}));
        Assert.Throws<StudyException>(()=>Read(d with{TraceLots=false}));
    }
    [Fact] public void IntegralPurchasesStillAllowExactContinuousAllocation()
    {
        var d=Model();var p=d.Planning!;d=d with{Planning=p with{Activities=p.Activities.Select(a=>a with{Integer=true}).ToArray()}};
        var s=Read(d);var r=StudySolver.Solve(s);
        Assert.Equal("ProvenOptimal",r.Status);Assert.Equal(Q.Of(16),r.Result!.Objective);
        Assert.Equal(r.Result.Objective,StudyVerifier.Verify(s,r.Evidence!).Objective);
    }
}
