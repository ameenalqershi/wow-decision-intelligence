using ScaleBench;
using WowDi.Research.Decomposition;
using Xunit;

namespace WowDi.Research.Engine.Tests;

/// <summary>Phase 9: the phase-8 demand-capped setup big-M is valid only by dominance. Re-checked with mandatory batches
/// (found broken: 23/108 small plants lost their optimum; fixed by rounding the cap up to whole batches), terminal values,
/// change penalties and imposed production quantities (cap disabled).</summary>
public sealed class DemandCapTests
{
    [Fact]
    public void Capped_and_original_models_have_the_same_optimum_with_batches()
    {
        int compared=0;
        foreach(var sc in new[]{"demand-drop","raw-shortage"})for(int seed=1;seed<=6;seed++)foreach(var bs in new long[]{1,3,7})
        {
            PlantV2 G(){var g=PlantV2.Generate(2,4,seed,sc,true);if(bs>1)g.BatchSize=[bs,bs];return g;}
            var a=HighsBridge.Solve(G().BuildModel(),false,30,1);var gd=G();gd.DemandBigM=true;var b=HighsBridge.Solve(gd.BuildModel(),false,30,1);
            if(a.Status!="kOptimal")continue;
            Assert.Equal("kOptimal",b.Status);Assert.Equal(a.Objective!.Value,b.Objective!.Value,4);compared++;
        }
        Assert.True(compared>=30);
    }

    [Fact]
    public void The_cap_is_disabled_where_dominance_does_not_hold()
    {
        var g=PlantV2.Generate(2,4,1,"base",true);g.DemandBigM=true;
        Assert.Null(g.DemandCapUnsafe());
        g.BatchSize=[4,4];var capped=g.BigM(0,3);Assert.Equal(0,capped%4);   // whole batches
        var t=PlantV2.Generate(2,4,1,"base",true);t.DemandBigM=true;t.TerminalFg=[1,1];Assert.Equal("terminal value on finished goods",t.DemandCapUnsafe());
        var plain=PlantV2.Generate(2,4,1,"base",true);Assert.Equal(plain.BigM(0,3),t.BigM(0,3));
        var c=PlantV2.Generate(2,4,1,"base",true);c.DemandBigM=true;c.ChangePenalties=[];Assert.Equal("change penalties",c.DemandCapUnsafe());
        var f=PlantV2.Generate(2,4,1,"base",true);f.DemandBigM=true;f.Fixed=new(){[f.X(0,0)]=5};Assert.Equal("fixed production quantity",f.DemandCapUnsafe());
        var w=PlantV2.Generate(2,4,1,"base",true);w.DemandBigM=true;w.Fixed=new(){[w.W(0)]=1};Assert.Null(w.DemandCapUnsafe());   // maintenance calendar is not production
    }
}
