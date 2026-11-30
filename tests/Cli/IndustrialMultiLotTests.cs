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
    [Fact] public void FefoCompetingOrdersExactOracleAndReplay()
    {
        var d=Model();d=d with{Lots=[d.Lots![0],d.Lots[1] with{ExpiresOn=D.AddDays(10)}]};
        var s=Read(d);var r=StudySolver.Solve(s,"min-fefo");
        Assert.Equal("ProvenOptimal",r.Status);Assert.Equal(Q.Of(40),r.Result!.Objective);
        Assert.Equal(r.Result.Objective,r.Result.LowerBound);
        Assert.Equal("unit-days",r.Result.ObjectiveUnit);
        Assert.Equal(r.Result.Objective,StudyVerifier.Verify(s,r.Evidence!).Objective);
        var bad=new Dictionary<string,Q>(r.Evidence!.Decisions){["allocation|O2|B"]=1};
        Assert.Throws<StudyException>(()=>StudyVerifier.Verify(s,r.Evidence with{Decisions=bad}));
    }
    [Fact] public void FefoPrefersExpiryNotPurchasePrice()
    {
        var d=Model();var p=d.Planning!;
        d=d with{Orders=[d.Orders[0]],Lots=[d.Lots![0] with{ExpiresOn=D.AddDays(10)},d.Lots[1]],Planning=p};
        var s=Read(d);var r=StudySolver.Solve(s,"min-fefo");
        Assert.Equal("ProvenOptimal",r.Status);Assert.Equal(Q.Zero,r.Result!.Objective);
        Assert.Equal(Q.Of(5),r.Evidence!.Decisions["allocation|O1|B"]);
        Assert.Equal(Q.Of(7),StudySolver.Solve(s).Result!.Objective);
    }
    [Fact] public void FefoRejectsSoftDeliveryAndHonorsCancellation()
    {
        var d=Model();var s=Read(d with{Orders=[d.Orders[0] with{MinimumDelivery=0,ShortfallPenalty=1},d.Orders[1]]});
        Assert.Throws<StudyException>(()=>StudySolver.Solve(s,"min-fefo"));
        using var c=new CancellationTokenSource();c.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(()=>StudySolver.Solve(Read(d),"min-fefo",token:c.Token));
    }
    [Theory]
    [InlineData(3,5,2,7)]
    [InlineData(4,5,0,4)]
    [InlineData(5,5,8,0)]
    [InlineData(4,4,3,3)]
    public void FefoExhaustiveAllocationOracle(int a,int b,int ea,int eb)
    {
        var d=Model();var p=d.Planning!;
        d=d with{Lots=[d.Lots![0] with{ExpiresOn=D.AddDays(ea)},d.Lots[1] with{ExpiresOn=D.AddDays(eb)}],Planning=p with{Activities=[p.Activities[0] with{Maximum=a},p.Activities[1] with{Maximum=b}]}};
        var expected=Enumerable.Range(0,6).Where(x=>x+3<=a&&5-x<=b).Select(x=>(x+3)*ea+(5-x)*eb).ToArray();
        var s=Read(d);var r=StudySolver.Solve(s,"min-fefo");
        if(expected.Length==0){Assert.Equal("ProvenInfeasible",r.Status);return;}
        Assert.Equal("ProvenOptimal",r.Status);Assert.Equal(Q.Of(expected.Min()),r.Result!.Objective);
        Assert.Equal(r.Result.Objective,StudyVerifier.Verify(s,r.Evidence!).LowerBound);
        Assert.Throws<StudyException>(()=>StudyVerifier.Verify(s,r.Evidence! with{RevisionId="wrong"}));
    }
    [Fact] public void FefoEligibilityOverridesExpiryAndAvailabilityOrder()
    {
        var d=Model();d=d with{Lots=[d.Lots![0] with{AvailableFrom=D.AddDays(-10),ExpiresOn=D.AddDays(20)},d.Lots[1] with{AvailableFrom=D.AddDays(-1)}]};
        var s=Read(d);var r=StudySolver.Solve(s,"min-fefo");
        Assert.Equal("ProvenOptimal",r.Status);Assert.Equal(Q.Of(60),r.Result!.Objective);
        Assert.Equal(Q.Of(5),r.Evidence!.Decisions["allocation|O1|B"]);
        Assert.Equal(Q.Of(3),r.Evidence.Decisions["allocation|O2|A"]);
    }
    [Fact] public void FefoRejectsImplicitShortageInSolverAndIndependentVerifier()
    {
        var d=Model();
        var s=Read(d with{Orders=[d.Orders[0] with{ShortfallPenalty=1},d.Orders[1]]});
        Assert.Throws<StudyException>(()=>StudySolver.Solve(s,"min-fefo"));
        var cost=StudySolver.Solve(s);
        Assert.NotNull(cost.Evidence);
        Assert.Throws<StudyException>(()=>StudyVerifier.Verify(s,cost.Evidence! with{Goal="min-fefo"}));
    }
    [Fact] public void FefoExplicitFullDeliveryWithPenaltyCannotShort()
    {
        var d=Model();var p=d.Planning!;
        d=d with{Orders=[d.Orders[0] with{MinimumDelivery=5,ShortfallPenalty=1},d.Orders[1]],
            Lots=[d.Lots![0] with{ExpiresOn=D.AddDays(2)},d.Lots[1] with{ExpiresOn=D.AddDays(4)}]};
        var s=Read(d);var r=StudySolver.Solve(s,"min-fefo");
        Assert.Equal("ProvenOptimal",r.Status);
        Assert.Equal(Q.Of(24),r.Result!.Objective);
        Assert.Equal(Q.Of(5),r.Result.Delivered!["O1"]);
        var bad=new Dictionary<string,Q>(r.Evidence!.Decisions){["short|O1"]=1};
        Assert.Throws<StudyException>(()=>StudyVerifier.Verify(s,r.Evidence with{Decisions=bad}));
    }
    [Fact] public void FefoBudgetOverridesExpiryPreference()
    {
        var d=Model();var p=d.Planning!;
        d=d with{Orders=[d.Orders[0]],Lots=[d.Lots![0] with{ExpiresOn=D.AddDays(10)},d.Lots[1]],
            Planning=p with{Budgets=[new("cash",["raw"],7)]}};
        var s=Read(d);var r=StudySolver.Solve(s,"min-fefo");
        Assert.Equal("ProvenOptimal",r.Status);
        Assert.Equal(Q.Of(40),r.Result!.Objective);
        Assert.Equal(Q.Of(7),r.Result.CashSpend);
        Assert.Equal(r.Result.Objective,StudyVerifier.Verify(s,r.Evidence!).LowerBound);
    }
    [Fact] public void FefoRejectsUnweightedMixedPhysicalUnits()
    {
        var d=Model();var p=d.Planning!;
        d=d with{Orders=[d.Orders[0] with{EligibleLots=["B"]},d.Orders[1] with{Item="other",Unit="kg"}],
            Lots=[d.Lots![0] with{Item="other",Unit="kg"},d.Lots[1]],
            Planning=p with{Activities=[p.Activities[0] with{Flows=[p.Activities[0].Flows[0] with{Item="other",Unit="kg"}]},p.Activities[1]]}};
        var s=Read(d);
        Assert.Throws<StudyException>(()=>StudySolver.Solve(s,"min-fefo"));
        var cost=StudySolver.Solve(s);Assert.NotNull(cost.Evidence);
        Assert.Throws<StudyException>(()=>StudyVerifier.Verify(s,cost.Evidence! with{Goal="min-fefo"}));
    }
}
