using WowDi.IndustrialPlanning;
using WowDi.Research.Sparse;
using Xunit;
namespace WowDi.Cli.Tests;
public sealed class IndustrialLinkedCapacityTests
{
    static readonly DateOnly D=new(2026,12,1);
    static StudyData Model(int n,int capacity,int weight=2,bool mandatory=false)
    {
        var orders=Enumerable.Range(0,n).Select(i=>new Order("o"+i,"part"+i,"ea",D,1)).ToArray();
        var activities=orders.SelectMany((o,i)=>new[]{
            new Activity("fast"+i,"purchase",D,1,[new(o.Item,"ea",D,1)],Integer:true,Uses:[new("shared","slot",D,weight)],Costs:new(){{"raw",1}}),
            new Activity("slow"+i,"purchase",D,1,[new(o.Item,"ea",D,1)],Integer:true,Uses:mandatory?[new("shared","slot",D,weight)]:null,Costs:new(){{"raw",5}})}).ToArray();
        return new("wowdi.industrial-planning/1","demo","linked","r1",orders,"USD",new(activities,[new("shared","slot",D,capacity)],LinkedCapacityProof:true));
    }
    static IndustrialStudy Read(StudyData d)=>IndustrialStudy.Read(StudyWire.Encode(d));
    [Fact] public void ExactIntegerOptimumWithSharedCapacityAndNoRelaxationGap()
    {
        var d=Model(3,3);var s=Read(d);var r=StudySolver.Solve(s);
        Assert.Equal("ProvenOptimal",r.Status);Assert.Equal("exact-linked-capacity-dp",r.Method);Assert.Equal(Q.Of(11),r.Result!.Objective);
        Assert.Equal(r.Result.Objective,r.Result.LowerBound);
        var cold=StudySolver.Solve(Read(d with{Planning=d.Planning! with{LinkedCapacityProof=null}}));
        Assert.Equal(r.Result.Objective,cold.Result!.Objective);Assert.Equal("ProvenOptimal",cold.Status);
        var p=r.Evidence!;
        Assert.Throws<StudyException>(()=>StudyVerifier.Verify(s,p with{Decisions=new(){{"activity|slow0",1},{"activity|slow1",1},{"activity|slow2",1}}}));
        Assert.Throws<StudyException>(()=>StudyVerifier.Verify(s,p with{Decisions=new(){{"activity|fast0",1},{"activity|fast1",1},{"activity|slow2",1}}}));
        Assert.Throws<StudyException>(()=>StudyVerifier.Verify(s,p with{Witness="linked-capacity-infeasibility",Decisions=[]}));
        Assert.Throws<StudyException>(()=>StudyVerifier.Verify(Read(Model(3,4)),p));
    }
    [Fact] public void ExactInfeasibilityAndZeroCapacity()
    {
        var r=StudySolver.Solve(Read(Model(3,5,mandatory:true)));Assert.Equal("ProvenInfeasible",r.Status);
        Assert.Equal("ProvenOptimal",StudySolver.Solve(Read(Model(3,0))).Status);
        Assert.Equal(Q.Of(15),StudySolver.Solve(Read(Model(3,0))).Result!.Objective);
    }
    [Fact] public void HeterogeneousRationalCasesMatchIndependentCartesianOracle()
    {
        var rng=new Random(421);
        for(int trial=0;trial<48;trial++)
        {
            const int n=5;
            int cap=rng.Next(0,15);var d=Model(n,cap);var p=d.Planning!;
            var a=p.Activities.Select(x=>{int w=rng.Next(0,5);return x with{Uses=w==0?null:[new("shared","slot",D,w)],Costs=new(){{"raw",Q.Of(rng.Next(0,20),3)}}};}).ToArray();
            d=d with{Planning=p with{Activities=a}};
            Q? best=null;
            for(int mask=0;mask<(1<<n);mask++)
            {
                Q weight=0,cost=0;
                for(int j=0;j<n;j++){var x=a[2*j+((mask>>j)&1)];weight+=x.Uses?.Single().Amount??Q.Zero;cost+=x.Costs!["raw"];}
                if(weight<=cap&&(best is null||cost<best.Value))best=cost;
            }
            var s=Read(d);var r=StudySolver.Solve(s);
            Assert.Equal(best is null?"ProvenInfeasible":"ProvenOptimal",r.Status);
            Assert.Equal(best,r.Result!.Objective);Assert.Equal(best,r.Result.LowerBound);
            Assert.Equal(r.Status,StudyVerifier.Verify(s,r.Evidence!).Status);
        }
    }
    [Fact] public void LargeCoupledBinarySelectionAndAdmissionGuards()
    {
        var d=Model(256,128,1);var r=StudySolver.Solve(Read(d));
        Assert.Equal("ProvenOptimal",r.Status);Assert.Equal(Q.Of(768),r.Result!.Objective);
        var p=d.Planning!;
        Assert.Throws<StudyException>(()=>Read(d with{Planning=p with{Activities=[p.Activities[0] with{Integer=false},..p.Activities[1..]]}}));
        Assert.Throws<StudyException>(()=>Read(d with{Planning=p with{Capacities=[p.Capacities![0] with{Limit=Q.Of(1,2)}]}}));
        Assert.Throws<StudyException>(()=>Read(d with{Orders=[d.Orders[0] with{ShortfallPenalty=1},..d.Orders[1..]]}));
        Assert.Throws<StudyException>(()=>Read(d with{Planning=p with{Budgets=[new("extra",["raw"],1)]}}));
    }
}
