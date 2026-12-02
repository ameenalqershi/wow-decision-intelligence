using System.Text.Json;
using WowDi.Research.Decomposition;
using WowDi.Research.Engine;
using Xunit;

namespace WowDi.Research.Engine.Tests;

/// <summary>Factory decisions with management-defined objectives: weights convert each measure into currency (chosen by
/// management), limits are hard, the engine never picks priorities; trade-offs move in the expected direction.</summary>
public sealed class FactoryObjectiveTests
{
    private static readonly StandaloneEngine E=new(Path.Combine(Path.GetTempPath(),"wowdi-fo-unused"));
    private static FamilyRun Run(FactoryData fd,double budget=8)
    {
        var el=JsonSerializer.SerializeToElement(fd,Json.Options);
        return E.Execute(new("wowdi.engine.request/1","fo","factory",new(WowDi.Research.Families.RequiredEvidence.ExactFeasible,budget,1,1024),el,Manifests.Synthetic("factory",el)),false,(_,_)=>{}).Run;
    }
    private static FactoryIntake_Kpi Kpi(FactoryData fd,FamilyRun r)
    {
        var (g,f,_,_)=FactoryIntake.Admit(JsonSerializer.SerializeToElement(fd,Json.Options));
        var k=FactoryKpi.Of(f!,g!,r.Candidate!.Value.GetProperty("columns").Deserialize<long[]>()!);return new(k.MaxInventory,k.Energy,k.LostSales,k.OvertimeShifts);
    }
    private sealed record FactoryIntake_Kpi(long Inv,long Energy,long Lost,long Ot);
    private static FactoryData Small(int seed)=>FactoryIntake.FromPlant(PlantV2.Generate(3,4,seed,"base",false));

    [Fact]
    public void Unknown_or_negative_priorities_are_rejected()
    {
        var fd=Small(1);
        Assert.Contains(Run(fd with{Objectives=new(new Dictionary<string,long>{["happiness"]=1},null)}).Rejections,w=>w.Contains("unknown measure",StringComparison.Ordinal));
        Assert.Contains(Run(fd with{Objectives=new(new Dictionary<string,long>{["energy"]=-1},null)}).Rejections,w=>w.Contains("weights",StringComparison.Ordinal));
        Assert.Contains(Run(fd with{Objectives=new(null,null)}).Rejections,w=>w.Contains("weights and/or limits",StringComparison.Ordinal));
    }

    [Fact]
    public void Hard_limits_are_never_exceeded()
    {
        for(int s=1;s<=5;s++)
        {
            var fd=Small(s);var free=Run(fd);Assert.True(free.Found,free.Detail);var k0=Kpi(fd,free);
            var lim=new Dictionary<string,long>{["energy"]=k0.Energy*7/10,["inventory"]=Math.Max(0,k0.Inv/2)};
            var r=Run(fd with{Objectives=new(null,lim)});
            if(r.Found){var k=Kpi(fd,r);Assert.True(k.Energy<=lim["energy"]&&k.Inv<=lim["inventory"],$"seed {s}: {k} vs {string.Join(",",lim)}");}
            else Assert.Null(r.Candidate);   // abstains rather than exceed a limit
        }
    }

    [Fact]
    public void A_larger_energy_weight_never_increases_energy_of_proven_optimal_plans()
    {
        int compared=0;
        for(int s=1;s<=4;s++)
        {
            var fd=Small(10+s);long? prevE=null;
            foreach(var w in new long[]{0,20,200})
            {
                var r=Run(fd with{Objectives=new(new Dictionary<string,long>{["energy"]=w},null)},10);
                if(!(r.Found&&r.Bound==r.Objective)){prevE=null;continue;}   // only proven optima are comparable
                var e=Kpi(fd,r).Energy;if(prevE is {} pe){Assert.True(e<=pe,$"seed {s}: weight {w} energy {e} > {pe}");compared++;}prevE=e;
            }
        }
        Assert.True(compared>=2,$"only {compared} proven comparisons");
    }
}
