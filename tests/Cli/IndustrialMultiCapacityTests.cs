using WowDi.IndustrialPlanning;
using WowDi.Research.Sparse;
using Xunit;
namespace WowDi.Cli.Tests;
public sealed class IndustrialMultiCapacityTests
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
    [Fact] public void ExactMultiResourceFrontierMatchesIndependentOracle()
    {
        for(int k=2;k<=4;k++)
        for(int seed=0;seed<24;seed++)
        {
            var d=Model(5,Enumerable.Range(0,k).Select(i=>(seed+i*3)%12).ToArray(),seed);
            var z=Oracle(d);var s=Read(d);var r=StudySolver.Solve(s);
            Assert.Equal(z is null?"ProvenInfeasible":"ProvenOptimal",r.Status);
            Assert.Equal(z,r.Result!.Objective);Assert.Equal(z,r.Result.LowerBound);
            Assert.Equal(r.Status,StudyVerifier.Verify(s,r.Evidence!).Status);
        }
    }
    [Fact] public void ZeroResourceAndRadixCarryCannotLeakCapacity()
    {
        var d=Model(1,[0,2],1);var p=d.Planning!;
        var a=p.Activities.Select(a=>a with{Uses=[new("r0","slot",D,1)],Costs=new(){{"raw",1}}}).ToArray();
        Assert.Equal("ProvenInfeasible",StudySolver.Solve(Read(d with{Planning=p with{Activities=a}})).Status);
        var duplicate=a[0] with{Uses=[new("r0","slot",D,1),new("r0","slot",D,1)]};
        Assert.Throws<StudyException>(()=>Read(d with{Planning=p with{Activities=[duplicate,..a[1..]]}}));
        var excessive=Model(1,[10000,10000],2);
        Assert.Throws<StudyException>(()=>Read(excessive));
    }
    [Fact] public void SharedResourceOrderDoesNotChangeOptimum()
    {
        var d=Model(4,[8,8,8],7);var p=d.Planning!;var r=StudySolver.Solve(Read(d));
        var next=Read(d with{RevisionId="r2",Planning=p with{Capacities=p.Capacities!.Reverse().ToArray()}});
        var x=StudySolver.Solve(next);
        Assert.Equal(r.Status,x.Status);Assert.Equal(r.Result!.Objective,x.Result!.Objective);
        Assert.Throws<StudyException>(()=>StudyVerifier.Verify(next,r.Evidence!));
    }
}
