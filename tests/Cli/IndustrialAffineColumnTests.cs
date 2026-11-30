using WowDi.IndustrialPlanning;
using WowDi.Research.Sparse;
using Xunit;
namespace WowDi.Cli.Tests;

public sealed class IndustrialAffineColumnTests
{
    static readonly DateOnly D=new(2026,12,1);
    static IndustrialStudy Read(StudyData d)=>IndustrialStudy.Read(StudyWire.Encode(d));
    static StudyData Packs(int capacity=8,bool integer=true,bool bothInteger=false)
    {
        var orders=Enumerable.Range(0,4).Select(i=>new Order("o"+i,"part"+i,"ea",D,3,RevenuePerUnit:10)).ToArray();
        var acts=orders.SelectMany((o,i)=>new[]{
            new Activity("pack"+i,"purchase",D,1000,[new(o.Item,"ea",D,2)],Integer:integer,Uses:[new("line","hour",D,1)],Costs:new(){{"raw",1}}),
            new Activity("each"+i,"purchase",D,1000,[new(o.Item,"ea",D,1)],Integer:bothInteger,Uses:[new("line","hour",D,1)],Costs:new(){{"raw",3}})}).ToArray();
        var metric=new ImpactMetric("impact","kg","synthetic",acts.ToDictionary(a=>a.Id,a=>a.Id.StartsWith("pack")?Q.One:Q.Of(3)),30);
        return new("wowdi.industrial-planning/1","demo","affine","r1",orders,"USD",new(acts,[new("line","hour",D,capacity)],Metrics:[metric]));
    }
    [Theory]
    [InlineData("min-cost",16)]
    [InlineData("min-net-cost",-104)]
    [InlineData("min-metric:impact",16)]
    public void MixedAffineRecoveryPreservesOriginalIntegerBranchAndBound(string goal,int expected)
    {
        var s=Read(Packs());var r=StudySolver.Solve(s,goal);
        Assert.Equal("ProvenOptimal",r.Status);Assert.Equal(Q.Of(expected),r.Result!.Objective);
        Assert.Equal(r.Result.Objective,r.Result.LowerBound);
        Assert.Equal(4,r.Reduction!.AffinePivots);Assert.Equal(4,r.Reduction.ReducedVariables);
        Assert.Equal(8,r.Evidence!.Decisions.Count);
        Assert.Equal(r.Result.Objective,StudyVerifier.Verify(s,r.Evidence).LowerBound);
        var original=StudySolver.Solve(s,false,goal);
        Assert.Equal(r.Result.Objective,original.Result!.Objective);Assert.Equal(r.Result.LowerBound,original.Result.LowerBound);
        var bad=new Dictionary<string,Q>(r.Evidence.Decisions);bad.Remove("activity|each0");
        Assert.Throws<StudyException>(()=>StudyVerifier.Verify(s,r.Evidence with{Decisions=bad}));
    }
    [Fact] public void LiftInfeasibilityAndIntegralProjection()
    {
        var s=Read(Packs(7));var r=StudySolver.Solve(s);
        Assert.Equal("ProvenInfeasible",r.Status);Assert.Equal(4,r.Reduction!.AffinePivots);
        Assert.Equal(r.Status,StudyVerifier.Verify(s,r.Evidence!).Status);
        var integer=Read(Packs(bothInteger:true));var q=StudySolver.Solve(integer);
        Assert.Equal("ProvenOptimal",q.Status);Assert.Equal(4,q.Reduction!.AffinePivots);
        Assert.Equal(Q.Of(16),q.Result!.Objective);
        Assert.Equal(q.Result.Objective,StudyVerifier.Verify(integer,q.Evidence!).LowerBound);
    }
    [Fact] public void RationalNegativePivotAndBoxConstraintsMatchOriginalSolve()
    {
        // Each pair of raw-production alternatives is coupled through one raw
        // balance and a final demand; negative flow coefficients occur in pivots.
        var orders=Enumerable.Range(0,2).Select(i=>new Order("o"+i,"out"+i,"ea",D,3)).ToArray();
        var acts=orders.SelectMany((o,i)=>new[]{
            new Activity("buy"+i,"purchase",D,10,[new("raw"+i,"kg",D,1)],Costs:new(){{"raw",2}}),
            new Activity("buy2-"+i,"purchase",D,10,[new("raw"+i,"kg",D,1)],Costs:new(){{"raw",3}}),
            new Activity("make"+i,"production",D,10,[new("raw"+i,"kg",D,-Q.Of(3,2)),new(o.Item,"ea",D,1)],Uses:[new("line","hour",D,1)],Costs:new(){{"process",1}}),
            new Activity("make2-"+i,"production",D,10,[new("raw"+i,"kg",D,-1),new(o.Item,"ea",D,1)],Uses:[new("line","hour",D,2)],Costs:new(){{"process",2}})}).ToArray();
        var s=Read(new("wowdi.industrial-planning/1","demo","affine","r2",orders,"USD",new(acts,[new("line","hour",D,8)])));
        var a=StudySolver.Solve(s);var b=StudySolver.Solve(s,enableAffineReduction:false);
        Assert.Equal("ProvenOptimal",a.Status);Assert.Equal(b.Result!.Objective,a.Result!.Objective);
        Assert.Equal(a.Result.Objective,a.Result.LowerBound);Assert.True(a.Reduction!.AffinePivots>0);
        Assert.Equal(a.Result.Objective,StudyVerifier.Verify(s,a.Evidence!).LowerBound);
    }
    [Fact] public void IntegerProjectionWithFractionalCoefficientsIsNotApplied()
    {
        var s=Packs(bothInteger:true);var p=s.Planning!;
        // 2x+3y=3, neither coefficient divides the other. Integer
        // substitution would silently lose the original congruence condition.
        s=s with{Planning=p with{Activities=p.Activities.Select(a=>a.Id.StartsWith("each")?a with{Flows=[a.Flows[0] with{Amount=3}]}:a).ToArray()}};
        var input=Read(s);var r=StudySolver.Solve(input);
        Assert.Null(r.Reduction?.AffinePivots);
        Assert.Equal("ProvenOptimal",r.Status);Assert.Equal(Q.Of(12),r.Result!.Objective);
    }
    [Fact] public void NegativePivotRetainsBoxAndRationalSourceQuantities()
    {
        var buy=new Activity("buy","purchase",D,10,[new("raw","kg",D,1)],Costs:new(){{"raw",2}});
        var special=new Activity("make","production",D,1,[new("raw","kg",D,-Q.Of(3,2)),new("out","ea",D,1)],Costs:new(){{"process",1}});
        var alternatives=Enumerable.Range(0,8).Select(i=>new Activity("alternative"+i,"production",D,10,[new("out","ea",D,1)],Costs:new(){{"process",5+i}})).ToArray();
        var input=Read(new("wowdi.industrial-planning/1","demo","affine","negative",[new("o","out","ea",D,3)],"USD",new([buy,special,..alternatives])));
        var r=StudySolver.Solve(input);
        Assert.Equal("ProvenOptimal",r.Status);Assert.Equal(Q.Of(14),r.Result!.Objective);
        Assert.Equal(1,r.Reduction!.AffinePivots);
        Assert.Equal(Q.Of(3,2),r.Evidence!.Decisions["activity|buy"]);
        Assert.Equal(Q.One,r.Evidence.Decisions["activity|make"]);
        Assert.Equal(r.Result.Objective,StudyVerifier.Verify(input,r.Evidence).LowerBound);
    }
    [Fact] public void FillInGrowthFallsBackWithoutDroppingConstraints()
    {
        var activities=Enumerable.Range(0,8).Select(i=>new Activity("a"+i,"purchase",D,10,[new("out","ea",D,1)],Uses:[new("r"+i,"hour",D,1)],Costs:new(){{"raw",i+1}})).ToArray();
        var caps=Enumerable.Range(0,8).Select(i=>new Capacity("r"+i,"hour",D,i==0?1:10)).ToArray();
        var input=Read(new("wowdi.industrial-planning/1","demo","affine","fill",[new("o","out","ea",D,3)],"USD",new(activities,caps)));
        var r=StudySolver.Solve(input);
        Assert.Null(r.Reduction?.AffinePivots);Assert.Equal("ProvenOptimal",r.Status);
        Assert.Equal(Q.Of(5),r.Result!.Objective);Assert.Equal(r.Result.Objective,r.Result.LowerBound);
    }
    [Fact] public void SeededIntegerModelsMatchIndependentExactOracle()
    {
        for(int seed=0;seed<24;seed++)
        {
            var rng=new Random(seed);
            var d=Packs(bothInteger:true);var p=d.Planning!;
            var acts=p.Activities.Select(a=>a with{
                Maximum=20,Flows=[a.Flows[0] with{Amount=1}],
                Costs=new(){{"raw",Q.Of(rng.Next(1,18),3)}},
                Uses=[new("line","hour",D,Q.Of(rng.Next(1,7),2))]}).ToArray();
            int capacity=8+seed%7;
            d=d with{Planning=p with{Activities=acts,Metrics=null,Capacities=[new("line","hour",D,capacity)]}};
            Q? best=null;
            for(int a=0;a<=3;a++)for(int b=0;b<=3;b++)for(int c=0;c<=3;c++)for(int e=0;e<=3;e++)
            {
                int[] x=[a,3-a,b,3-b,c,3-c,e,3-e];
                Q use=0,cost=0;
                for(int j=0;j<x.Length;j++){use+=x[j]*acts[j].Uses![0].Amount;cost+=x[j]*acts[j].Costs!["raw"];}
                if(use<=capacity&&(best is null||cost<best.Value))best=cost;
            }
            var study=Read(d);var r=StudySolver.Solve(study);
            Assert.Equal(best is null?"ProvenInfeasible":"ProvenOptimal",r.Status);
            Assert.Equal(best,r.Result!.Objective);Assert.Equal(best,r.Result.LowerBound);
            Assert.Equal(4,r.Reduction!.AffinePivots);
            Assert.Equal(r.Status,StudyVerifier.Verify(study,r.Evidence!).Status);
        }
    }
    [Fact] public void BinaryProjectionAndCancellation()
    {
        var orders=Enumerable.Range(0,8).Select(i=>new Order("o"+i,"p"+i,"ea",D,1)).ToArray();
        var acts=orders.SelectMany((o,i)=>new[]{
            new Activity("fast"+i,"purchase",D,1,[new(o.Item,"ea",D,1)],Integer:true,Uses:[new("line","slot",D,1)],Costs:new(){{"raw",1}}),
            new Activity("slow"+i,"purchase",D,1,[new(o.Item,"ea",D,1)],Integer:true,Costs:new(){{"raw",3}})}).ToArray();
        // A declared impact row excludes the specialized linked profile.
        var metric=new ImpactMetric("impact","kg","synthetic",acts.ToDictionary(a=>a.Id,a=>Q.One),8);
        var study=Read(new("wowdi.industrial-planning/1","demo","affine","binary",orders,"USD",new(acts,[new("line","slot",D,4)],Metrics:[metric])));
        var result=StudySolver.Solve(study);
        Assert.Equal("ProvenOptimal",result.Status);Assert.Equal(Q.Of(16),result.Result!.Objective);
        Assert.Equal(8,result.Reduction!.AffinePivots);Assert.Equal(8,result.Reduction.ReducedVariables);
        Assert.Equal(result.Result.Objective,StudyVerifier.Verify(study,result.Evidence!).LowerBound);
        using var cancel=new CancellationTokenSource();cancel.Cancel();
        Assert.Throws<OperationCanceledException>(()=>StudySolver.Solve(study,token:cancel.Token));
    }
}
