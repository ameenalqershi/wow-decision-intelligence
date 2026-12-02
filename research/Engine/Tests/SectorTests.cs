using System.Text.Json;
using WowDi.Research.Engine;
using Xunit;

namespace WowDi.Research.Engine.Tests;

/// <summary>Sector presets: accepted plans respect the sector rules (FIFO shelf life, whole batches) checked independently
/// of the model; the plain rule plan that ignores them is never accepted.</summary>
public sealed class SectorTests
{
    private static readonly StandaloneEngine E=new(Path.Combine(Path.GetTempPath(),"wowdi-sec-unused"));

    [Theory]
    [InlineData("food")][InlineData("pharma")][InlineData("metals")][InlineData("furniture")][InlineData("textiles")][InlineData("plastics")]
    public void Every_sector_yields_verified_plans_that_respect_its_rules(string sector)
    {
        foreach(var seed in new[]{1,2})
        {
            var r=Sectors.Run(E,sector,6,seed,4);
            Assert.True(r.SectorRulesHold,$"{sector} seed {seed}: accepted plan breaks a sector rule");
            Assert.True(r.Verdict is "ExactFeasible" or "CertifiedGap" or "ProvenOptimal",$"{sector} seed {seed}: {r.Verdict}");
            if(sector=="pharma")Assert.NotEqual("ok",r.RuleStatus);   // the department rule ignores whole batches (lot-for-lot happens to respect short shelf lives)
        }
    }

    [Fact]
    public void Independent_fifo_check_catches_expired_stock_and_broken_batches()
    {
        var fd=Sectors.Make("pharma",4,3);var el=JsonSerializer.SerializeToElement(fd,Json.Options);
        var (g,f,_,_)=WowDi.Research.Engine.FactoryIntake.Admit(el);
        var x=g!.WithDeviations(g.Baseline("siloed"));
        Assert.NotNull(FactoryKpi.SectorViolation(f!,g,x));   // rule plan: arbitrary lot sizes
        var bs=f!.Products[0].BatchSize!.Value;var y=new long[x.Length];y[g.X(0,0)]=bs;y[g.F(0,0)]=bs;
        for(int t=1;t<g.T;t++)y[g.F(0,t)]=bs;   // never sold: ages beyond 6 periods
        Assert.Contains("older than its shelf life",FactoryKpi.SectorViolation(f,g,y));
        y[g.X(0,0)]=bs+1;Assert.Contains("batches",FactoryKpi.SectorViolation(f,g,y));
    }
}
