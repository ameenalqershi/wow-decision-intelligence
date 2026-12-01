using WowDi.Research.Families;
using Xunit;

namespace WowDi.Research.Families.Tests;

/// <summary>Every selector branch pinned on the decision-relevant fields (strategy, budget split, parallelism,
/// abstention, proof route); history ranking pinned on regret direction, ties and negative objectives.</summary>
public sealed class SelectorMutationTests
{
    private static ProblemFeatures F(string fam,RequiredEvidence req,long nnz=1000,int cores=1,bool dec=false,int vars=100,string shape="s")=>
        new(fam,shape,vars,100,nnz,1,dec,10,cores,req);

    [Theory]
    [InlineData("lp",RequiredEvidence.ProvenOptimal,"highs","soplex+safe-bound",false)]
    [InlineData("lot-sizing",RequiredEvidence.CertifiedGap,"lagrangian","lagrangian-potentials",false)]
    [InlineData("flowshop",RequiredEvidence.ExactFeasible,"neh+iterated-greedy","two-machine-bound",false)]
    [InlineData("flowshop",RequiredEvidence.ProvenOptimal,"neh+iterated-greedy","two-machine-bound",false)]
    [InlineData("vrptw",RequiredEvidence.ExactFeasible,"alns","none",false)]
    [InlineData("vrptw",RequiredEvidence.CertifiedGap,"alns","ng-route-lasdon-bound",false)]
    [InlineData("jobshop",RequiredEvidence.CertifiedGap,"cp-sat","one-machine-preemptive-bound",false)]
    [InlineData("factory",RequiredEvidence.CertifiedGap,"portfolio","lS-tightened-safe-bound",false)]
    public void RuleDecisions(string fam,RequiredEvidence req,string first,string proof,bool parallel)
    {
        var p=new Selector().Decide(F(fam,req));
        Assert.False(p.Abstain);Assert.Equal(first,p.Steps[0].Strategy);Assert.Equal(proof,p.ProofRoute);Assert.Equal(parallel,p.Parallel);
        Assert.Equal(1.0,p.Steps.Sum(s=>s.BudgetFraction),9);
    }

    [Fact]
    public void ProofRequirementsChangeTheSecondStepAndAbstentions()
    {
        var s=new Selector();
        var fs=s.Decide(F("flowshop",RequiredEvidence.ProvenOptimal));Assert.Equal(2,fs.Steps.Count);Assert.Equal("neh+iterated-greedy",fs.Steps[1].WarmStartFrom);
        Assert.Single(s.Decide(F("flowshop",RequiredEvidence.ExactFeasible)).Steps);
        var vr=s.Decide(F("vrptw",RequiredEvidence.CertifiedGap));Assert.Equal("ng-route-column-generation",vr.Steps[1].Strategy);Assert.Equal(0.5,vr.Steps[0].BudgetFraction);
        Assert.Single(s.Decide(F("vrptw",RequiredEvidence.ExactFeasible)).Steps);
        Assert.True(s.Decide(F("jobshop",RequiredEvidence.ProvenOptimal,vars:401)).Abstain);
        Assert.False(s.Decide(F("jobshop",RequiredEvidence.ProvenOptimal,vars:400)).Abstain);
        Assert.False(s.Decide(F("mip",RequiredEvidence.ProvenOptimal,nnz:5_000)).Abstain);          // boundary: 5,000 nonzeros allowed
        Assert.True(s.Decide(F("mip",RequiredEvidence.ProvenOptimal,nnz:5_001)).Abstain);
        Assert.Equal("scip-exact+vipr",s.Decide(F("mip",RequiredEvidence.ProvenOptimal)).Steps[1].Strategy);
        var dec=s.Decide(F("mip",RequiredEvidence.CertifiedGap,dec:true));Assert.Equal("lagrangian",dec.Steps[0].Strategy);Assert.False(dec.Abstain);
        var one=s.Decide(F("mip",RequiredEvidence.ExactFeasible,cores:1));Assert.Single(one.Steps);Assert.Equal(1.0,one.Steps[0].BudgetFraction);Assert.False(one.Parallel);
        var two=s.Decide(F("mip",RequiredEvidence.ExactFeasible,cores:2));Assert.Equal(["highs-mip","cp-sat"],two.Steps.Select(x=>x.Strategy));Assert.True(two.Parallel);
        Assert.False(s.Decide(F("lp",RequiredEvidence.ProvenOptimal)).Parallel);
    }

    [Fact]
    public void HistoryPicksTheLowestMeanRegretIncludingNegativeObjectives()
    {
        var s=new Selector{MinObservations=2};var obs=new List<Selector.Observation>();
        // profit model: objectives are negative; "mip" is best (-100), "rule" 10% worse (-90)
        for(int i=0;i<3;i++){obs.Add(new("factory","20",$"i{i}","mip",1,-100));obs.Add(new("factory","20",$"i{i}","rule",1,-90));}
        s.Train(obs);
        Assert.Equal("mip",s.Learned("factory","20",["mip","rule"]));
        Assert.Equal("mip",s.Decide(F("factory",RequiredEvidence.CertifiedGap,shape:"20")).Steps[0].Strategy);
        // regret direction: the larger objective must never win in minimisation
        var t=new Selector{MinObservations=1};t.Train([new("x","a","i","lo",1,100),new("x","a","i","hi",1,150)]);
        Assert.Equal("lo",t.Learned("x","a",["lo","hi"]));
        // ties broken by name (deterministic)
        var u=new Selector{MinObservations=1};u.Train([new("x","a","i","b",1,7),new("x","a","i","a",1,7)]);Assert.Equal("a",u.Learned("x","a",["a","b"]));
        // a strategy that is not a candidate is never returned
        Assert.Null(t.Learned("x","a",["other"]));
        // mean, not sum: one bad run among many good ones does not outweigh a consistently mediocre strategy
        var v=new Selector{MinObservations=1};var o2=new List<Selector.Observation>();
        for(int i=0;i<9;i++){o2.Add(new("y","a",$"k{i}","spiky",1,100));o2.Add(new("y","a",$"k{i}","steady",1,104));}
        o2.Add(new("y","a","k9","spiky",1,130));o2.Add(new("y","a","k9","steady",1,104));
        v.Train(o2);Assert.Equal("spiky",v.Learned("y","a",["spiky","steady"]));     // mean regret: spiky 0.30/10 = 0.03 < steady 0.04
    }
}
