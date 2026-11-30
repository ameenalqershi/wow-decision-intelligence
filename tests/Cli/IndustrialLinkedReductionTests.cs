using WowDi.IndustrialPlanning;
using WowDi.Research.Sparse;
using Xunit;
namespace WowDi.Cli.Tests;
public sealed class IndustrialLinkedReductionTests
{
    static readonly DateOnly D=new(2026,12,1);
    static StudyData Model(int n,int[] caps,int seed)
    {
        var rng=new Random(seed);
        var orders=Enumerable.Range(0,n).Select(i=>new Order("o"+i,"part"+i,"ea",D,1)).ToArray();
        var resources=caps.Select((c,k)=>new Capacity("r"+k,"slot",D,c)).ToArray();
        var acts=orders.SelectMany((o,i)=>Enumerable.Range(0,3).Select(j=>new Activity("a"+i+"-"+j,"purchase",D,1,
            [new(o.Item,"ea",D,1)],Integer:true,
            Uses:resources.Select(r=>new Use(r.Resource,r.Unit,D,rng.Next(0,4))).Where(u=>u.Amount>0).ToArray(),
            Costs:new(){{"raw",Q.Of(rng.Next(0,25),3)}}))).ToArray();
        return new("wowdi.industrial-planning/1","demo","multicap","r1",orders,"USD",new(acts,resources,LinkedCapacityProof:true));
    }
    static IndustrialStudy Read(StudyData d)=>IndustrialStudy.Read(StudyWire.Encode(d));
    static Q? Oracle(StudyData d)
    {
        var p=d.Planning!;var caps=p.Capacities!;Q? best=null;var use=new Q[caps.Length];
        void Walk(int i,Q cost)
        {
            if(i==d.Orders.Length){if(best is null||cost<best)best=cost;return;}
            foreach(var a in p.Activities.Skip(i*3).Take(3))
            {
                var u=caps.Select(c=>a.Uses!.Where(x=>x.Resource==c.Resource).Aggregate(Q.Zero,(s,x)=>s+x.Amount)).ToArray();
                if(u.Where((x,k)=>use[k]+x>caps[k].Limit).Any())continue;
                for(int k=0;k<u.Length;k++)use[k]+=u[k];
                Walk(i+1,cost+a.Costs!["raw"]);
                for(int k=0;k<u.Length;k++)use[k]-=u[k];
            }
        }
        Walk(0,0);return best;
    }
    [Fact] public void ExactReductionMatchesOriginalCartesianOracle()
    {
        for(int k=1;k<=4;k++)
        for(int seed=0;seed<12;seed++)
        {
            var d=Model(4,Enumerable.Range(0,k).Select(i=>(seed+i*3)%7).ToArray(),seed);
            var p=d.Planning!;
            var scaled=d with{Planning=p with{
                ReduceLinkedCapacity=true,
                Capacities=p.Capacities!.Select((c,i)=>c with{Limit=c.Limit*(i+2)+i+1}).ToArray(),
                Activities=p.Activities.Select(a=>a with{Uses=a.Uses!.Select(u=>u with{Amount=u.Amount*(int.Parse(u.Resource[1..])+2)}).ToArray()}).ToArray()}};
            Q? z=Oracle(d);Assert.Equal(z,Oracle(scaled));
            var s=Read(scaled);var r=StudySolver.Solve(s);
            Assert.Equal(z is null?"ProvenInfeasible":"ProvenOptimal",r.Status);
            Assert.Equal(z,r.Result!.Objective);Assert.Equal(z,r.Result.LowerBound);
            Assert.Equal(r.Status,StudyVerifier.Verify(s,r.Evidence!).Status);
        }
    }
    [Fact] public void LargeIntegralScaleAndUnusedRowsAreReducedWithoutRoundingDecisions()
    {
        var d=Model(4,[5,5],1);var p=d.Planning!;
        var acts=p.Activities.Select(a=>a with{Uses=a.Uses!.Where(u=>u.Resource=="r0").Select(u=>u with{Amount=u.Amount*100000}).ToArray()}).ToArray();
        var scaled=d with{Planning=p with{ReduceLinkedCapacity=true,Activities=acts,Capacities=[p.Capacities![0] with{Limit=599999},p.Capacities[1] with{Limit=1000000000}]}};
        var expected=Oracle(scaled);var s=Read(scaled);var r=StudySolver.Solve(s);
        Assert.Equal(expected,r.Result!.Objective);Assert.Equal(expected,r.Result.LowerBound);
        Assert.Throws<StudyException>(()=>Read(scaled with{Planning=scaled.Planning! with{ReduceLinkedCapacity=false}}));
        Assert.Throws<StudyException>(()=>Read(scaled with{Planning=scaled.Planning! with{LinkedCapacityProof=false}}));
    }
    [Fact] public void GlobalDivisorChangeInvalidatesBothMemoryDirections()
    {
        var d=Model(4,[9],1);var p=d.Planning!;
        var a=p.Activities.Select(x=>x with{Uses=[new("r0","slot",D,x.Id.EndsWith("-0")?4:8)]}).ToArray();
        d=d with{Planning=p with{Activities=a,ReduceLinkedCapacity=true,Capacities=[p.Capacities![0] with{Limit=33}]}};
        var baseline=Read(d);var baseRun=StudySolver.Solve(baseline);
        Assert.Equal("ProvenOptimal",baseRun.Status);
        var verifier=VerifiedLinkedMemory.Capture(baseline,baseRun.Evidence!,3);
        var solver=LinkedSolverMemory.Capture(baseline,3);
        StudyData Change(int i,string rev)=>d with{RevisionId=rev,Planning=d.Planning! with{Activities=a.Select((x,j)=>j==i?x with{Uses=[new("r0","slot",D,2)]}:x).ToArray()}};
        var revised=Read(Change(11,"r2"));var r=StudySolver.Solve(revised);
        Assert.Equal(0,verifier.Replay(revised,r.Evidence!).ReusedGroups);
        var next=Read(Change(0,"r3"));var q=solver.Solve(next);
        Assert.Equal(0,q.ReusedGroups);Assert.Equal(StudySolver.Solve(next).Result!.Objective,q.Run.Result!.Objective);
    }
}
