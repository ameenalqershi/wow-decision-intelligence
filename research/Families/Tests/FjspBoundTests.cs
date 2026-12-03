using WowDi.Research.Families;
using Xunit;

namespace WowDi.Research.Families.Tests;

/// <summary>Phase 9 weighted machine-load bound: valid for any weights (checked against proven CP-SAT optima on small
/// instances, including random adversarial weights), re-checkable from its certificate, never weaker than the plain load bound.</summary>
public sealed class FjspBoundTests
{
    [Fact]
    public void Weighted_load_bound_never_exceeds_a_proven_optimum()
    {
        int proven=0,tighter=0;var r=new Random(99);
        for(int seed=0;seed<40;seed++)
        {
            var f=Fjsp.Generate("b"+seed,4+seed%3,3,3,seed,industrial:false);
            var res=FjspSolvers.CpSat(f,10,1,seed);
            if(res.Status!="Optimal"||res.Objective is not {} opt)continue;
            proven++;
            Assert.Equal(opt,FjspVerifier.Check(f,res.Schedule!).Makespan);
            var (b,w)=FjspBounds.WeightedLoadBound(f);
            Assert.True(b<=opt,$"{f.Name}: bound {b} > proven optimum {opt}");
            Assert.Equal(b,FjspBounds.Check(f,w));
            Assert.True(FjspVerifier.LowerBound(f)<=opt);
            for(int k=0;k<20;k++){var v=Enumerable.Range(0,f.Machines).Select(_=>(long)r.Next(0,50)).ToArray();if(v.Sum()==0)continue;Assert.True(FjspBounds.Check(f,v)<=opt);}
            var plain=(f.Ops.Sum(o=>o.Sum(op=>(long)op.Min(a=>a.Duration)))+f.Machines-1)/f.Machines;
            Assert.True(b>=plain);if(b>plain)tighter++;
        }
        Assert.True(proven>=25,$"only {proven} proven optima");
    }

    [Fact]
    public void Brandimarte_bounds_mk06_mk10_are_certified()
    {
        const string dir="/root/wow-di-bench/fjsp";
        if(!File.Exists(Path.Combine(dir,"mk06.txt")))return;   // public benchmark files are not in the repository
        foreach(var (n,old,bkv) in new[]{("mk06",33L,57L),("mk10",165L,189L)})
        {
            var f=Fjsp.Parse(n,File.ReadAllText(Path.Combine(dir,n+".txt")),true);
            var (b,w)=FjspBounds.WeightedLoadBound(f);
            Assert.Equal(b,FjspBounds.Check(f,w));Assert.True(b>old);Assert.True(b<=bkv);
        }
    }

    [Fact]
    public void Certificate_check_rejects_malformed_weights()
    {
        var f=Fjsp.Generate("c",3,3,2,1,industrial:false);
        Assert.Throws<ArgumentException>(()=>FjspBounds.Check(f,[1,1]));
        Assert.Throws<ArgumentException>(()=>FjspBounds.Check(f,[1,-1,1]));
        Assert.Throws<ArgumentException>(()=>FjspBounds.Check(f,[0,0,0]));
        // indicator weights reproduce the single-machine subset bound
        var only0=f.Ops.SelectMany(o=>o).Where(op=>op.All(a=>a.Machine==0)).Sum(op=>(long)op.Min(a=>a.Duration));
        Assert.Equal(only0,FjspBounds.Check(f,[1,0,0]));
    }
}
