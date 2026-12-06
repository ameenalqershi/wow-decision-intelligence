using Xunit;

namespace WowDi.Research.Engine.Tests;

/// <summary>Phase 9 statistical confidence: the intervals must actually cover the truth at (about) the stated rate. The
/// truth is computed from a very large independent sample of the same synthetic world.</summary>
public sealed class ConfidenceTests
{
    [Fact]
    public void Quantiles_are_the_textbook_values()
    {
        Assert.Equal(1.959964,UncertainPlanning.NormalQuantile(0.975),5);Assert.Equal(2.575829,UncertainPlanning.NormalQuantile(0.995),5);
        Assert.Equal(-1.644854,UncertainPlanning.NormalQuantile(0.05),5);Assert.Equal(0,UncertainPlanning.NormalQuantile(0.5),9);
        Assert.Equal(-3.090232,UncertainPlanning.NormalQuantile(0.001),5);Assert.Equal(3.090232,UncertainPlanning.NormalQuantile(0.999),5);
    }

    [Theory]
    [InlineData(0.90)]
    [InlineData(0.95)]
    public void Intervals_cover_the_true_values_at_the_stated_rate(double level)
    {
        var (u,big)=UncertainPlanning.World(31,"expected",products:3,trainScenarios:30,testScenarios:60_000);
        var q=UncertainPlanning.Solve(u,20)!;
        var truth=UncertainPlanning.OutOfSample(u,q,big,level);   // 60k samples: the 'true' mean and service levels
        int reps=300,n=200,meanHits=0,svcHits=0,svcTotal=0;var r=new Random(7);
        for(int k=0;k<reps;k++)
        {
            var s=Enumerable.Range(0,n).Select(_=>big[r.Next(big.Count)]).ToList();
            var c=UncertainPlanning.OutOfSample(u,q,s,level);
            if(c.MeanLow<=truth.MeanProfit&&truth.MeanProfit<=c.MeanHigh)meanHits++;
            for(int i=0;i<q.Length;i++){svcTotal++;if(c.ServiceLow[i]<=truth.Service[i]&&truth.Service[i]<=c.ServiceHigh[i])svcHits++;}
        }
        // binomial noise on 300 (900) repetitions: allow about three standard errors below the level
        Assert.InRange((double)meanHits/reps,level-0.06,1.0);
        Assert.InRange((double)svcHits/svcTotal,level-0.04,1.0);
    }

    [Fact]
    public void A_target_is_met_only_when_the_lower_end_reaches_it()
    {
        var (u,big)=UncertainPlanning.World(5,"expected",products:2,testScenarios:400);
        var q=UncertainPlanning.Solve(u,20)!;
        var c=UncertainPlanning.OutOfSample(u,q,big,0.95,target:0.5);
        for(int i=0;i<q.Length;i++)Assert.Equal(c.ServiceLow[i]>=0.5,c.TargetMet![i]);
        Assert.True(c.ServiceLow.Zip(c.Service).All(z=>z.First<=z.Second));
        Assert.Throws<ArgumentException>(()=>UncertainPlanning.OutOfSample(u,q,[big[0]]));
        Assert.Throws<ArgumentOutOfRangeException>(()=>UncertainPlanning.OutOfSample(u,q,big,1.0));
    }
}
