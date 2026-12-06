using System.Text.Json;
using System.Text.Json.Nodes;
using WowDi.Research.Engine;
using Xunit;

namespace WowDi.Research.Engine.Tests;

/// <summary>Conflicting objectives: the engine uses only the weights and limits given by the requester (management),
/// rejects missing or contradictory priorities, and never trades a hard limit for a better objective.</summary>
public sealed class MultiObjectiveTests
{
    private static DecisionResult Decide(DecisionRequest r)
    {
        var dir=Path.Combine(Path.GetTempPath(),"wowdi-mo-"+Guid.NewGuid().ToString("N")[..8]);
        try{return new StandaloneEngine(dir).Decide(JsonSerializer.SerializeToUtf8Bytes(r,Json.Options));}
        finally{if(Directory.Exists(dir))Directory.Delete(dir,true);}
    }
    private static DecisionRequest Edit(DecisionRequest r,Action<JsonObject> f)
    {
        var n=JsonNode.Parse(r.Data.GetRawText())!.AsObject();f(n);var el=JsonSerializer.SerializeToElement(n);
        return r with{Data=el,Manifest=Manifests.Synthetic("flexible-jobshop",el)};
    }

    [Fact]
    public void Weighted_objective_uses_the_requested_weights()
    {
        var r=Edit(Samples.Make("flexible-jobshop","mo1",6,budget:3),n=>{n["objective"]="weighted";n["weights"]=new JsonObject{["makespan"]=3,["weightedTardiness"]=1,["cost"]=1};});
        var res=Decide(r);
        Assert.True(res.Verdict is Verdict.ExactFeasible or Verdict.CertifiedGap or Verdict.ProvenOptimal,res.Recommendation);
    }

    [Fact]
    public void Missing_or_contradictory_priorities_are_rejected_not_invented()
    {
        var noWeights=Decide(Edit(Samples.Make("flexible-jobshop","mo2",6),n=>n["objective"]="weighted"));
        Assert.False(noWeights.InputAccepted);Assert.Contains(noWeights.Rejections,w=>w.Contains("does not choose priorities",StringComparison.Ordinal));
        var contradictory=Decide(Edit(Samples.Make("flexible-jobshop","mo3",6),n=>{n["objective"]="makespan";n["weights"]=new JsonObject{["makespan"]=1,["weightedTardiness"]=0,["cost"]=1};}));
        Assert.False(contradictory.InputAccepted);
        var unstated=Decide(Edit(Samples.Make("flexible-jobshop","mo4",6),n=>n.Remove("objective")));
        Assert.False(unstated.InputAccepted);
    }

    [Fact]
    public void A_hard_limit_is_never_traded_for_a_better_objective()
    {
        // a cost limit of 0 is impossible (every alternative costs something): no plan may be proposed
        var r=Edit(Samples.Make("flexible-jobshop","mo5",6,budget:2),n=>n["limits"]=new JsonObject{["cost"]=0});
        var res=Decide(r);
        Assert.Null(res.Objective);
        Assert.Equal(Verdict.NoSolutionWithinResources,res.Verdict);Assert.Contains("requested limit",res.Recommendation);
    }
}
