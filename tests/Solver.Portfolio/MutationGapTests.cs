using WowDi.Contracts;
using WowDi.Solver.Planning;
using WowDi.Verification.Bounds;
using Xunit;
using static WowDi.Solver.Portfolio.Tests.Fixtures;

namespace WowDi.Solver.Portfolio.Tests;

/// <summary>Written from the surviving-mutant analysis: minimization direction (all earlier portfolio fixtures maximized),
/// exact gap arithmetic, validation boundaries, cancelled-result fields, run identities and record ordering.</summary>
public sealed class MutationGapTests
{
    // min 2x0 + 3x1  s.t.  x0 + x1 >= 2 (written -x0 - x1 <= -2), x in [0,3]^2  -> optimum 4 at (2,0)
    private static Ilp Min()=>Build([3,3],[[-1,-1]],[-2],[2,3],false);
    private static PortfolioBudget B(int wallMs=2000)=>new(4000,4,1<<20,TimeSpan.FromMilliseconds(wallMs));

    [Fact]
    public async Task MinimizationSelectionFalsificationBoundAndGapAreDirectionCorrect()
    {
        var ilp=Min();
        var r=await PortfolioRunner.RunAsync(Request(ilp,B(),new(Enumerate:false)),
            [new SimulatedMember(Profile("a",SolverFamily.CpSat),ilp,Behaviour.LiarOptimal,0,new()),
             new SimulatedMember(Profile("b",SolverFamily.CpSat),ilp,Behaviour.HonestFeasible,0,new()),
             new SimulatedMember(Profile("c",SolverFamily.CpSat),ilp,Behaviour.HonestOptimal,0,new())]);
        Assert.Equal("4",r.Objective);Assert.Equal("c",r.Selected!.Solver.SolverId);   // lower is better
        Assert.Contains(r.Alerts,x=>x.Code=="portfolio.falsifiedOptimality"&&x.Solver.SolverId=="a"&&x.Witness!.SolverId=="c");
        Assert.Equal("4",r.BestBound);Assert.Equal("0",r.AbsoluteGap);
        // without the optimal member: the best verified point is above the honest bound 4 -> exact positive gap
        var g=await PortfolioRunner.RunAsync(Request(ilp,B(),new(Enumerate:false)),
            [new SimulatedMember(Profile("b",SolverFamily.CpSat),ilp,Behaviour.HonestFeasible,0,new())]);
        var v=int.Parse(g.Objective!,System.Globalization.CultureInfo.InvariantCulture);
        Assert.True(v>4);Assert.Equal("4",g.BestBound);Assert.Equal((v-4).ToString(System.Globalization.CultureInfo.InvariantCulture),g.AbsoluteGap);
    }

    [Fact]
    public async Task MinimizationConcordanceAndProofStops()
    {
        var ilp=Min();var hanger=new SimulatedMember(Profile("z",SolverFamily.CpSat),ilp,Behaviour.HangCooperative,0,new());
        var r=await PortfolioRunner.RunAsync(Request(ilp,B(5000),new(Enumerate:false,Stop:StopRule.Concordant)),
            [new SimulatedMember(Profile("a",SolverFamily.CpSat),ilp,Behaviour.HonestOptimal,0,new()),
             new SimulatedMember(Profile("h",SolverFamily.Highs),ilp,Behaviour.HonestOptimal,10,new()),hanger]);
        Assert.Equal(StopReason.Concordant,r.StopReason);Assert.True(hanger.SawCancellation);Assert.Equal(2,r.ConcordantAttestations);
        // a beaten attestation (liar from another family) must not form concordance in minimization either
        var l=await PortfolioRunner.RunAsync(Request(ilp,B(300),new(Enumerate:false,Stop:StopRule.Concordant)),
            [new SimulatedMember(Profile("a",SolverFamily.CpSat),ilp,Behaviour.HonestOptimal,0,new()),
             new SimulatedMember(Profile("h",SolverFamily.Highs),ilp,Behaviour.LiarOptimal,0,new()),
             new SimulatedMember(Profile("z",SolverFamily.CpSat),ilp,Behaviour.HangCooperative,0,new())]);
        Assert.Equal(StopReason.Completed,l.StopReason);
        var p=await PortfolioRunner.RunAsync(Request(ilp,B(5000),new()),
            [new SimulatedMember(Profile("a",SolverFamily.CpSat),ilp,Behaviour.HonestOptimal,0,new()),
             new SimulatedMember(Profile("z",SolverFamily.CpSat),ilp,Behaviour.HangCooperative,0,new())]);
        Assert.Equal(StopReason.Proof,p.StopReason);Assert.Equal(PortfolioStatus.ProvenOptimal,p.Status);
        Assert.Equal(EvidenceStrength.ExactEnumeration,p.Strength);Assert.Equal(EvidenceStrength.ExactEnumeration,p.BoundStrength);
    }

    [Fact]
    public async Task ValidationAcceptsExactLimitsAndRejectsJustBeyond()
    {
        var ilp=Min();var m=new SimulatedMember(Profile("a",SolverFamily.CpSat),ilp,Behaviour.HonestOptimal,0,new());
        var ok=Request(ilp,B(),new(Enumerate:false));
        await PortfolioRunner.RunAsync(ok with{RunId=new string('r',200)},[m]);
        await PortfolioRunner.RunAsync(ok with{Budget=new(4000,4096,1<<20,TimeSpan.FromMilliseconds(200))},[m]);
        await PortfolioRunner.RunAsync(ok with{Budget=new(1,1,1<<20,TimeSpan.FromDays(7))},[m]);
        await PortfolioRunner.RunAsync(ok with{CatalogBytes=Catalog.Concat(Enumerable.Repeat((byte)' ',262144-Catalog.Length)).ToArray()},[m]);
        await Assert.ThrowsAsync<ContractException>(()=>PortfolioRunner.RunAsync(ok with{Budget=new(4000,4097,1<<20,TimeSpan.FromSeconds(1))},[m]));
        await Assert.ThrowsAsync<ContractException>(()=>PortfolioRunner.RunAsync(ok with{RunId="  "},[m]));
        await Assert.ThrowsAsync<ArgumentNullException>(()=>PortfolioRunner.RunAsync(null!,[m]));
        await Assert.ThrowsAsync<ArgumentNullException>(()=>PortfolioRunner.RunAsync(ok,null!));
        var dup=new SimulatedMember(Profile("a",SolverFamily.Highs),ilp,Behaviour.HonestOptimal,0,new());   // same identity, other family
        Assert.Equal("portfolio.catalog",(await Assert.ThrowsAsync<ContractException>(()=>PortfolioRunner.RunAsync(ok,[m,dup]))).Code);
    }

    [Fact]
    public async Task CancelledResultCarriesNoDecision()
    {
        var ilp=Min();using var cts=new CancellationTokenSource(60);
        var r=await PortfolioRunner.RunAsync(Request(ilp,B(5000),new(Enumerate:false)),
            [new SimulatedMember(Profile("a",SolverFamily.CpSat),ilp,Behaviour.HonestOptimal,0,new()),
             new SimulatedMember(Profile("z",SolverFamily.CpSat),ilp,Behaviour.HangCooperative,0,new())],cts.Token);
        Assert.False(r.Accepted);Assert.Null(r.Selected);Assert.Null(r.Objective);Assert.Null(r.AbsoluteGap);
        Assert.Equal(EvidenceStrength.None,r.Strength);Assert.Equal(0,r.ConcordantAttestations);
        Assert.Equal(PortfolioStatus.Unknown,r.Status);Assert.Equal(StopReason.HostCancelled,r.StopReason);
        Assert.Contains(r.Alerts,x=>x.Code=="portfolio.cancelled");
    }

    [Fact]
    public async Task EscalationRecordsAreOrderedAndCarryStageRunIds()
    {
        var ilp=Min();
        var r=await PortfolioRunner.RunAsync(Request(ilp,B(),new(Mode:PortfolioMode.Escalate,Enumerate:false,Stop:StopRule.SingleAttestation),run:"esc"),
            [new SimulatedMember(Profile("b",SolverFamily.Highs),ilp,Behaviour.HonestFeasible,0,new()),
             new SimulatedMember(Profile("a",SolverFamily.CpSat),ilp,Behaviour.HonestFeasible,0,new())]);
        Assert.True(r.Escalated);
        Assert.Equal(["a","a","b"],r.Members.Select(m=>m.Solver.SolverId));                  // rank (CP-SAT preferred for all-integer), then stage
        Assert.Equal([0,1,1],r.Members.Select(m=>m.Stage));
        Assert.Equal("esc.m0",r.Members[0].Assignment!.RunId);Assert.Equal("esc.m0.s1",r.Members[1].Assignment!.RunId);
        Assert.Equal("esc.m1.s1",r.Members[2].Assignment!.RunId);
        Assert.Equal(SolverFamily.CpSat,r.Members[0].Family);
        // a member whose solver reports an Infeasible status without proof never yields ProvenInfeasible
        var lie=await PortfolioRunner.RunAsync(Request(ilp,B(),new(Enumerate:false)),[new SimulatedMember(Profile("a",SolverFamily.CpSat),ilp,Behaviour.ClaimInfeasible,0,new())]);
        Assert.Equal(PortfolioStatus.Unknown,lie.Status);Assert.False(lie.Accepted);
    }
}
