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

    private static ProblemFeatures Case(string n)=>n switch
    {
        "lp"=>F("lp",RequiredEvidence.ProvenOptimal),"fs-feas"=>F("flowshop",RequiredEvidence.ExactFeasible),"fs-proof"=>F("flowshop",RequiredEvidence.ProvenOptimal),
        "vr-feas"=>F("vrptw",RequiredEvidence.ExactFeasible),"vr-gap"=>F("vrptw",RequiredEvidence.CertifiedGap),"js-big"=>F("jobshop",RequiredEvidence.ProvenOptimal,vars:401),
        "js"=>F("jobshop",RequiredEvidence.CertifiedGap),"factory"=>F("factory",RequiredEvidence.CertifiedGap),"ls"=>F("lot-sizing",RequiredEvidence.CertifiedGap),
        "mip-proof"=>F("mip",RequiredEvidence.ProvenOptimal),"mip-big"=>F("mip",RequiredEvidence.ProvenOptimal,nnz:9000),"mip-dec"=>F("mip",RequiredEvidence.CertifiedGap,dec:true),
        "mip1"=>F("mip",RequiredEvidence.ExactFeasible),_=>F("mip",RequiredEvidence.ExactFeasible,cores:2),
    };
    private static string Show(Plan p)=>$"{string.Join(";",p.Steps.Select(s=>$"{s.Strategy}/{s.BudgetFraction.ToString(System.Globalization.CultureInfo.InvariantCulture)}/{s.WarmStartFrom}"))}|{p.Parallel}|{p.ProofRoute}|{p.Abstain}|{p.Reason}";

    /// <summary>The whole plan, explanation included, is a contract: the explanation is what management and the evidence
    /// record show for the choice, so a changed or emptied reason is a regression, not a cosmetic change.</summary>
    [Theory]
    [InlineData("lp","highs/0.6/;soplex-exact/0.4/highs|False|soplex+safe-bound|False|LP: HiGHS proposes, SoPlex exact + safe bound prove (9/9 Netlib proven, phase 4)")]
    [InlineData("fs-feas","neh+iterated-greedy/1/|False|two-machine-bound|False|rule: IG best at equal budget")]
    [InlineData("fs-proof","neh+iterated-greedy/0.5/;cp-sat (warm start)/0.5/neh+iterated-greedy|False|two-machine-bound|False|proof required: the only accepted proof is our bound meeting a verified makespan; CP-SAT optimality is a claim")]
    [InlineData("vr-feas","alns/1/|False|none|False|ALNS best at equal budget (rule) unless history says otherwise")]
    [InlineData("vr-gap","alns/0.5/;ng-route-column-generation/0.5/alns|False|ng-route-lasdon-bound|False|ALNS best at equal budget (rule) unless history says otherwise")]
    [InlineData("js-big","|False|none|True|job-shop proofs beyond ~400 operations are not deliverable by our independent bound -> abstain")]
    [InlineData("js","cp-sat/1/|False|one-machine-preemptive-bound|False|CP-SAT is state of the art for job shop (dispatch rules 21-32% worse at equal budget)")]
    [InlineData("factory","portfolio/1/|False|lS-tightened-safe-bound|False|rule: portfolio of verified candidates (no history)")]
    [InlineData("ls","lagrangian/1/|False|lagrangian-potentials|False|capacitated lot sizing: Lagrangian with exact certified bound, gap <= 0.081% up to 10M nonzeros (phase 4)")]
    [InlineData("mip-proof","highs-mip/0.3/;scip-exact+vipr/0.7/highs-mip|False|vipr+model-crosscheck|False|small MIP with proof required: SCIP exact + VIPR (5/19 MIPLIB proven, all <= 1,315 nonzeros, phase 4)")]
    [InlineData("mip-big","|False|none|True|proof required but no route has proven a MIP of this size -> abstain (do not claim)")]
    [InlineData("mip-dec","lagrangian/1/|False|lagrangian-potentials|False|decomposable coupling detected")]
    [InlineData("mip1","highs-mip/1/|False|safe-bound|False|general MIP: HiGHS (and CP-SAT when 2+ cores) with journaled incumbents; exact repair + safe bound gap")]
    [InlineData("mip2","highs-mip/0.5/;cp-sat/0.5/|True|safe-bound|False|general MIP: HiGHS (and CP-SAT when 2+ cores) with journaled incumbents; exact repair + safe bound gap")]
    public void Every_branch_produces_exactly_its_documented_plan(string name,string expected)=>Assert.Equal(expected,Show(new Selector().Decide(Case(name))));

    [Fact]
    public void History_changes_the_choice_and_says_so()
    {
        var s=new Selector{MinObservations=1};
        s.Train([new("flowshop","s","i","cp-sat equal wall",1,10),new("flowshop","s","i","neh+iterated-greedy",1,12),
                 new("factory","s","i","mip",1,10),new("factory","s","i","portfolio",1,11),
                 new("vrptw","s","i","ortools-routing-gls",1,10),new("vrptw","s","i","alns",1,11)]);
        Assert.Equal("cp-sat equal wall/1/|False|two-machine-bound|False|history: lowest mean regret",Show(s.Decide(F("flowshop",RequiredEvidence.ExactFeasible))));
        Assert.Equal("mip/1/|False|lS-tightened-safe-bound|False|history: lowest mean regret",Show(s.Decide(F("factory",RequiredEvidence.CertifiedGap))));
        Assert.Equal("ortools-routing-gls",s.Decide(F("vrptw",RequiredEvidence.ExactFeasible)).Steps[0].Strategy);
        // proof requirement overrides history for flow shop
        Assert.Equal("neh+iterated-greedy",s.Decide(F("flowshop",RequiredEvidence.ProvenOptimal)).Steps[0].Strategy);
        // unseen shape falls back to family-level history
        Assert.Equal("mip",s.Learned("factory","never-seen",["mip","portfolio"]));
        Assert.Null(new Selector().Learned("factory","s",["mip"]));
    }

    [Fact]
    public void Regret_is_relative_to_the_best_of_each_instance()
    {
        // B wins three times by a factor 2, A wins once by a factor 100: mean relative regret prefers A (0.75 vs 24.75);
        // measuring against the worst instead of the best would prefer B
        var s=new Selector{MinObservations=1};var o=new List<Selector.Observation>{new("x","a","g1","A",1,1),new("x","a","g1","B",1,100)};
        for(int g=2;g<=4;g++){o.Add(new("x","a",$"g{g}","A",1,2));o.Add(new("x","a",$"g{g}","B",1,1));}
        s.Train(o);Assert.Equal("A",s.Learned("x","a",["A","B"]));
        // scale = |best| (not 1): a 1000-unit instance where B is 2x worse must not dominate a 1-unit instance where A is 3x worse
        var t=new Selector{MinObservations=1};
        t.Train([new("x","a","big","A",1,1000),new("x","a","big","B",1,2000),new("x","a","small","A",1,3),new("x","a","small","B",1,1)]);
        Assert.Equal("B",t.Learned("x","a",["A","B"]));   // A: (0+2)/2 = 1 ; B: (1+0)/2 = 0.5
        // regret is a difference, not a sum: a strategy seen only on a positive instance where it is best must win
        var u=new Selector{MinObservations=1};
        u.Train([new("x","a","p","A",1,11),new("x","a","p","B",1,20),new("x","a","p","C",1,10),new("x","a","n","A",1,-100),new("x","a","n","B",1,-100)]);
        Assert.Equal("C",u.Learned("x","a",["A","B","C"]));
        // mean over the strategy's own observations (not sum times count)
        var v=new Selector{MinObservations=1};
        v.Train([new("x","a","g1","W",1,10),new("x","a","g1","A",1,15),
                 ..Enumerable.Range(2,3).SelectMany(g=>new Selector.Observation[]{new("x","a",$"g{g}","W",1,10),new("x","a",$"g{g}","B",1,13)})]);
        Assert.Equal("B",v.Learned("x","a",["A","B"]));   // A 0.5 once, B 0.3 three times
    }
}
