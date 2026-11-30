using WowDi.IndustrialPlanning;
using WowDi.Research.Sparse;
using Xunit;
namespace WowDi.Cli.Tests;

public sealed class IndustrialComponentStudyTests
{
    static readonly DateOnly D=new(2026,12,1);
    static IndustrialStudy Read(StudyData d)=>IndustrialStudy.Read(StudyWire.Encode(d));
    static StudyData Fixture(bool coupled=false,int budget=13)
    {
        var orders=Enumerable.Range(0,130).Select(i=>new Order("o"+i,"p"+i,"ea",D,3,RevenuePerUnit:10)).ToArray();
        var activities=orders.SelectMany((o,i)=>new[]{
            new Activity("pack"+i,"purchase",D,3,[new(o.Item,"ea",D,2)],Integer:true,
                Uses:coupled&&i<2?[new("shared","slot",D,1)]:null,Costs:new(){{coupled&&i<2?"shared":"raw",1}}),
            new Activity("each"+i,"purchase",D,3,[new(o.Item,"ea",D,1)],Integer:true,
                Costs:new(){{coupled&&i<2?"shared":"raw",3}})}).ToArray();
        return new("wowdi.industrial-planning/1","demo","components","r1",orders,"USD",
            new(activities,coupled?[new("shared","slot",D,1)]:null,coupled?[new("shared-budget",["shared"],budget)]:null,
                coupled?[new("impact","kg","synthetic",activities.ToDictionary(a=>a.Id,a=>a.Id is "pack2" or "each2" or "pack3" or "each3"?Q.One:Q.Zero),4)]:null));
    }
    [Fact] public void HundredsOfIntegerActivitiesHaveExactComponentComposition()
    {
        var s=Read(Fixture());var r=StudySolver.Solve(s,"min-net-cost");
        Assert.Equal("ProvenOptimal",r.Status);Assert.Equal("exact-component-composition",r.Method);
        Assert.Equal(Q.Of(-3380),r.Result!.Objective);Assert.Equal(r.Result.Objective,r.Result.LowerBound);
        Assert.Equal(130,r.Evidence!.Components!.Length);
        Assert.Equal(r.Result.Objective,StudyVerifier.Verify(s,r.Evidence).Objective);
        Assert.Throws<StudyException>(()=>StudyVerifier.Verify(s,r.Evidence with{Components=r.Evidence.Components[..^1]}));
        Assert.Throws<StudyException>(()=>StudyVerifier.Verify(s,r.Evidence with{Components=[..r.Evidence.Components.Reverse()]}));
        var bad=new Dictionary<string,Q>(r.Evidence.Decisions);bad.Remove("activity|pack0");
        Assert.Throws<StudyException>(()=>StudyVerifier.Verify(s,r.Evidence with{Decisions=bad}));
        Assert.Throws<StudyException>(()=>StudyVerifier.Verify(s,r.Evidence with{Witness="plan"}));
    }
    [Fact] public void CouplingsAreRetainedAndOriginalBoundIsExact()
    {
        var s=Read(Fixture(true));var r=StudySolver.Solve(s);
        Assert.Equal("ProvenOptimal",r.Status);Assert.Equal("exact-component-composition",r.Method);
        Assert.Equal(Q.Of(525),r.Result!.Objective);Assert.Equal(128,r.Evidence!.Components!.Length);
        Assert.Equal(Q.One,r.Result.ResourceUse!["resource|shared|2026-12-01"]);
        Assert.Equal(Q.Of(4),r.Result.MetricTotals!["impact"]);
        var v=StudySolver.Solve(s,"min-metric:impact");
        Assert.Equal("ProvenOptimal",v.Status);Assert.Equal(Q.Of(4),v.Result!.Objective);
        Assert.Equal(Q.Of(4),v.Result.LowerBound);
        Assert.Equal(r.Result.Objective,StudyVerifier.Verify(s,r.Evidence).LowerBound);
        var independent=Read(Fixture());
        Assert.Throws<StudyException>(()=>StudyVerifier.Verify(independent,r.Evidence with{SourceSha256=independent.SourceSha256}));
    }
    [Fact] public void AContradictoryComponentProvesGlobalInfeasibility()
    {
        var s=Read(Fixture(true,12));var r=StudySolver.Solve(s);
        Assert.Equal("ProvenInfeasible",r.Status);Assert.Equal("exact-component-composition",r.Method);
        Assert.Single(r.Evidence!.Components!);Assert.Empty(r.Evidence.Decisions);
        Assert.Equal(r.Status,StudyVerifier.Verify(s,r.Evidence).Status);
        var possible=Read(Fixture(true,13));
        Assert.Throws<StudyException>(()=>StudyVerifier.Verify(possible,r.Evidence with{SourceSha256=possible.SourceSha256}));
        using var c=new CancellationTokenSource();c.Cancel();
        Assert.Throws<OperationCanceledException>(()=>StudySolver.Solve(s,token:c.Token));
    }
}
