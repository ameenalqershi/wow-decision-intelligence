using WowDi.IndustrialPlanning;
using WowDi.Research.Sparse;
using Xunit;
namespace WowDi.Cli.Tests;
public sealed class IndustrialLotTraceTests
{
    static readonly DateOnly D=new(2026,12,1),Next=D.AddDays(1);
    static StudyData Model()=>new("wowdi.industrial-planning/1","demo","trace","r1",
        [new("order","finished","ea",Next,3,"warehouse",Lot:"F")],"USD",
        new([
            new("receipt","purchase",D,6,[new("raw","kg",D,1,Lot:"R")],Costs:new(){{"raw",1}}),
            new("mix","production",D,3,[new("raw","kg",D,-2,Lot:"R"),new("middle","ea",D,1,Lot:"M")],Costs:new(){{"process",2}}),
            new("carry","carry",D,3,[new("middle","ea",D,-1,Lot:"M"),new("middle","ea",Next,1,Lot:"M")],Costs:[]),
            new("finish","production",Next,3,[new("middle","ea",Next,-1,Lot:"M"),new("finished","ea",Next,1,Lot:"F")],Costs:new(){{"process",1}}),
            new("ship","transfer",Next,3,[new("finished","ea",Next,-1,Lot:"F"),new("finished","ea",Next,1,"warehouse","F")],Costs:new(){{"transport",1}})
        ]),Lots:[new("R","raw","kg",D,Next),new("M","middle","ea",D,Next),new("F","finished","ea",Next,Next)],TraceLots:true);
    static IndustrialStudy Read(StudyData s)=>IndustrialStudy.Read(StudyWire.Encode(s));
    [Fact] public void ExactMultistageOrderLineageWithMovement()
    {
        var s=Read(Model());var r=StudySolver.Solve(s);
        Assert.Equal("ProvenOptimal",r.Status);Assert.Equal(Q.Of(18),r.Result!.Objective);
        var report=StudyReport.Build(s,r.Evidence!);
        var trace=report.Trace!;var delivery=Assert.Single(trace.Deliveries);
        Assert.Equal("F",delivery.Lot);Assert.Equal(Q.Of(3),delivery.Quantity);
        Assert.Equal(new[]{"M","R"},delivery.AncestorLots);
        var raw=trace.Origins.Single(x=>x.Lot=="R");Assert.Equal(Q.Of(6),raw.Quantity);Assert.Empty(raw.Inputs);
        var middle=trace.Origins.Single(x=>x.Lot=="M");Assert.Equal(Q.Of(6),Assert.Single(middle.Inputs).Quantity);
        var finish=trace.Origins.Single(x=>x.Lot=="F");Assert.Equal("M",Assert.Single(finish.Inputs).Lot);
        Assert.Equal("F",Assert.Single(report.Orders!).Lot);
        var forged=r.Evidence! with{Decisions=new(r.Evidence!.Decisions){{"activity|unknown",1}}};
        Assert.Throws<StudyException>(()=>StudyReport.Build(s,forged));
        Assert.Throws<StudyException>(()=>StudyVerifier.Verify(Read(Model() with{RevisionId="r2"}),r.Evidence!));
    }
    [Fact] public void StrictAdmissionRejectsAmbiguousOrMissingOriginAndPooling()
    {
        var s=Model();var p=s.Planning!;var a=p.Activities;
        Assert.Throws<StudyException>(()=>Read(s with{TraceLots=false}));
        Assert.Throws<StudyException>(()=>Read(s with{Orders=[s.Orders[0] with{Lot=null}]}));
        Assert.Throws<StudyException>(()=>Read(s with{Orders=[s.Orders[0] with{Lot="R"}]}));
        Assert.Throws<StudyException>(()=>Read(s with{Planning=p with{Activities=[..a,a[0] with{Id="second-receipt"}]}}));
        Assert.Throws<StudyException>(()=>Read(s with{Planning=p with{Activities=a[1..]}}));
        Assert.Throws<StudyException>(()=>Read(s with{Planning=p with{Activities=[..a,new("pool","release-lot",D,1,[new("raw","kg",D,-1,Lot:"R"),new("raw","kg",D,1)],Costs:[])]}}));
        Assert.Throws<StudyException>(()=>Read(s with{Orders=[s.Orders[0] with{Day=Next.AddDays(1)}]}));
    }
    [Fact] public void CyclicProductionCannotCreateTraceableMaterial()
    {
        var s=Model();var p=s.Planning!;var a=p.Activities;
        var loop=a[0] with{Kind="production",Flows=[new("middle","ea",D,-1,Lot:"M"),new("raw","kg",D,1,Lot:"R")]};
        Assert.Throws<StudyException>(()=>Read(s with{Planning=p with{Activities=[loop,..a[1..]]}}));
    }
    [Fact] public void ZeroDeliveryDoesNotInventAncestry()
    {
        var d=Model();d=d with{Orders=[d.Orders[0] with{MinimumDelivery=0,ShortfallPenalty=0}]};
        var s=Read(d);var r=StudySolver.Solve(s);var trace=StudyReport.Build(s,r.Evidence!).Trace!;
        Assert.Empty(trace.Origins);var o=Assert.Single(trace.Deliveries);Assert.Equal(Q.Zero,o.Quantity);Assert.Empty(o.AncestorLots);
    }
}
