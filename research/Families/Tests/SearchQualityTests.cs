using WowDi.Research.Families;
using Xunit;

namespace WowDi.Research.Families.Tests;

/// <summary>Deterministic (iteration-capped, seeded) quality tests: a mutant that weakens the search (operators,
/// acceptance, insertion, regret, adaptive weights) produces worse verified objectives and fails here, even though the
/// exact verifier would still accept its (worse) plans. Thresholds come from the unmutated code with margin.</summary>
public sealed class SearchQualityTests
{
    static long? Brute(Vrptw p)
    {
        int n=p.Nodes-1;long? best=null;var routes=new List<List<int>>();
        void Rec(int c)
        {
            if(c>n){var v=VrptwVerifier.Check(p,routes);if(v.Valid&&(best is null||v.Distance<best))best=v.Distance;return;}
            for(int ri=0;ri<routes.Count;ri++)for(int pos=0;pos<=routes[ri].Count;pos++){routes[ri].Insert(pos,c);Rec(c+1);routes[ri].RemoveAt(pos);}
            if(routes.Count<p.Vehicles){routes.Add([c]);Rec(c+1);routes.RemoveAt(routes.Count-1);}
        }
        Rec(1);return best;
    }
    static Vrptw Inst(int seed,int n)
    {
        var r=new Random(seed);int k=n+1;var due=Enumerable.Range(0,k).Select(i=>i==0?6000L:r.Next(600,3000)).ToArray();
        return new Vrptw{Name="q"+seed,Vehicles=3,Capacity=r.Next(15,40),X=Enumerable.Range(0,k).Select(_=>r.Next(0,60)).ToArray(),Y=Enumerable.Range(0,k).Select(_=>r.Next(0,60)).ToArray(),
            Demand=Enumerable.Range(0,k).Select(i=>i==0?0:r.Next(1,10)).ToArray(),Ready=due.Select((d,i)=>i==0?0:Math.Max(0,d-r.Next(200,1500))).ToArray(),Due=due,
            Service=Enumerable.Range(0,k).Select(i=>i==0?0L:r.Next(0,80)).ToArray()};
    }

    [Fact]
    public void AlnsReachesTheBruteForceOptimumOnSmallInstances()
    {
        int optimal=0,total=0;double worst=0;
        for(int s=0;s<40;s++)
        {
            var p=Inst(s,7);var opt=Brute(p);if(opt is null)continue;total++;
            var a=VrptwAlns.Solve(p,TimeSpan.FromMinutes(5),s,maxIterations:600);
            Assert.NotNull(a.Routes);var v=VrptwVerifier.Check(p,a.Routes!,a.Distance);Assert.True(v.Valid,v.Detail);
            if(v.Distance==opt)optimal++;worst=Math.Max(worst,(v.Distance-opt.Value)/(double)opt.Value);
        }
        Assert.True(total>=30,$"only {total} feasible instances");
        Assert.True(optimal>=total-1,$"optimum reached on {optimal}/{total}");                 // measured: all
        Assert.True(worst<=0.02,$"worst gap to the optimum {worst:P2}");
    }

    [Fact]
    public void AlnsIsDeterministicForAFixedSeedAndIterationCap()
    {
        var p=Inst(3,7);
        var a=VrptwAlns.Solve(p,TimeSpan.FromMinutes(5),9,maxIterations:300);var b=VrptwAlns.Solve(p,TimeSpan.FromMinutes(5),9,maxIterations:300);
        Assert.Equal(a.Distance,b.Distance);Assert.Equal(300,a.Iterations);
    }

    [Fact]
    public void IteratedGreedyReachesTheOptimumAndBeatsNeh()
    {
        int better=0;
        for(int s=0;s<60;s++)
        {
            var r=new Random(s);var f=FlowShop.Random($"q{s}",r.Next(5,8),r.Next(2,5),s);
            var bb=FlowShopBnB.Solve(f,FlowShopSearch.Neh(f),FlowShopVerifier.Check(f,FlowShopSearch.Neh(f)).Makespan,TimeSpan.FromSeconds(20));Assert.True(bb.Proven);
            var ig=FlowShopSearch.IteratedGreedy(f,TimeSpan.FromMinutes(5),s,maxIterations:200);
            Assert.Equal(bb.Best,ig.Makespan);                                               // measured: optimum on all 60
            if(ig.Makespan<ig.NehMakespan)better++;
        }
        Assert.True(better>=7,$"IG improved NEH on only {better}/60");                    // measured 9/60 (NEH is often optimal at this size)
        var ta=FlowShop.Taillard("ta001",20,5,873654221);
        Assert.Equal(1278,FlowShopSearch.IteratedGreedy(ta,TimeSpan.FromMinutes(5),1,maxIterations:400).Makespan);   // published optimum
    }
}
