using WowDi.Research.Engine;
using Xunit;

namespace WowDi.Research.Engine.Tests;

/// <summary>Rolling-horizon policies (phase 8): firm purchase orders are never changed, not even when the guarded freeze
/// re-opens a week; the liquidity policy only goes below the reserve in weeks recorded as escalations; every executed week
/// is exactly verified.</summary>
public sealed class HorizonTests
{
    [Theory]
    [InlineData("engine-12+freeze1g+firm")]
    [InlineData("engine-4+stab+cash+firm")]
    public void Firm_orders_are_irrevocable_and_every_week_is_verified(string policy)
    {
        var pol=Horizon.Policies.Single(p=>p.Name==policy);
        var run=Horizon.Study(4,6,2,0.5,[pol],[4,6])[0];
        Assert.Equal(0,run.Unverified);
        for(int w=1;w<run.ExecutedPurchases!.Length;w++)
            Assert.Equal(run.PlannedNextPurchases![w-1],run.ExecutedPurchases[w]);   // confirmed last week -> executed this week, unchanged
    }

    [Fact]
    public void Liquidity_policy_breaks_the_reserve_only_in_escalated_weeks()
    {
        var pol=Horizon.Policies.Single(p=>p.Name=="engine-4+stab+cash+firm");
        foreach(var seed in new[]{1,2,3})
        {
            var run=Horizon.Study(4,8,seed,0.5,[pol],[8])[0];
            for(int w=0;w<run.Trace.Count;w++)
                if(run.Trace[w].Cash<Horizon.Reserve)
                    Assert.True(run.Trace.Take(w+1).Any(t=>t.Source.StartsWith("escalation",StringComparison.Ordinal)),$"seed {seed} week {w}: below reserve without an escalation");
        }
    }
}
