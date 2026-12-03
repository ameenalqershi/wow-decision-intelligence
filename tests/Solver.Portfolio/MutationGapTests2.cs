using WowDi.Contracts;
using WowDi.Solver.Planning;
using WowDi.Verification.Bounds;
using Xunit;
using static WowDi.Solver.Portfolio.Tests.Fixtures;

namespace WowDi.Solver.Portfolio.Tests;

/// <summary>Phase-5 survivor analysis (decision logic only): no proof without exact enumeration, colluding attestations
/// beaten by a verified incumbent never form concordance (minimisation), falsified engines never become the selection.</summary>
public sealed class MutationGapTests2
{
    private static Ilp Min()=>Build([3,3],[[-1,-1]],[-2],[2,3],false);   // min 2x0+3x1, x0+x1>=2 -> optimum 4
    private static PortfolioBudget B(int wallMs)=>new(4000,4,1<<20,TimeSpan.FromMilliseconds(wallMs));

    [Fact]
    public async Task AnOptimalityAttestationWithoutEnumerationIsNeverReportedAsProven()
    {
        var ilp=Min();
        var r=await PortfolioRunner.RunAsync(Request(ilp,B(2000),new(Enumerate:false)),
            [new SimulatedMember(Profile("a",SolverFamily.CpSat),ilp,Behaviour.HonestOptimal,0,new()),
             new SimulatedMember(Profile("h",SolverFamily.Highs),ilp,Behaviour.HonestOptimal,0,new())]);
        Assert.Equal("4",r.Objective);
        Assert.Equal(PortfolioStatus.VerifiedFeasible,r.Status);                 // two engines agree: still not a proof
        Assert.NotEqual(EvidenceStrength.ExactEnumeration,r.Strength);
        var p=await PortfolioRunner.RunAsync(Request(ilp,B(2000),new()),
            [new SimulatedMember(Profile("a",SolverFamily.CpSat),ilp,Behaviour.HonestOptimal,0,new())]);
        Assert.Equal(PortfolioStatus.ProvenOptimal,p.Status);Assert.Equal(EvidenceStrength.ExactEnumeration,p.Strength);
    }

    [Fact]
    public async Task CollidingAttestationsBeatenByAVerifiedIncumbentNeverStopTheRun()
    {
        // Two engines of different families attest "optimal" at the same WORSE value; a third member has already verified
        // the true optimum 4. Under Concordant the liars are beaten, so the run must not stop on them.
        var ilp=Min();var hanger=new SimulatedMember(Profile("z",SolverFamily.CpSat),ilp,Behaviour.HangCooperative,0,new());
        var r=await PortfolioRunner.RunAsync(Request(ilp,B(400),new(Enumerate:false,Stop:StopRule.Concordant)),
            [new SimulatedMember(Profile("c",SolverFamily.Highs),ilp,Behaviour.HonestOptimal,0,new()),
             new SimulatedMember(Profile("l1",SolverFamily.CpSat),ilp,Behaviour.LiarOptimal,60,new()),
             new SimulatedMember(Profile("l2",SolverFamily.Highs),ilp,Behaviour.LiarOptimal,60,new()),hanger]);
        Assert.NotEqual(StopReason.Concordant,r.StopReason);
        Assert.Equal("4",r.Objective);Assert.Equal("c",r.Selected!.Solver.SolverId);
        Assert.Contains(r.Alerts,x=>x.Code=="portfolio.falsifiedOptimality"&&x.Solver.SolverId=="l1");
        Assert.Contains(r.Alerts,x=>x.Code=="portfolio.falsifiedOptimality"&&x.Solver.SolverId=="l2");
    }

    [Fact]
    public async Task ClaimedInfeasibilityIsFalsifiedByAVerifiedIncumbent()
    {
        var ilp=Min();
        var r=await PortfolioRunner.RunAsync(Request(ilp,B(2000),new(Enumerate:false)),
            [new SimulatedMember(Profile("x",SolverFamily.CpSat),ilp,Behaviour.ClaimInfeasible,0,new()),
             new SimulatedMember(Profile("c",SolverFamily.Highs),ilp,Behaviour.HonestFeasible,0,new())]);
        Assert.Contains(r.Alerts,a=>a.Code=="portfolio.falsifiedInfeasibility"&&a.Solver.SolverId=="x"&&a.Witness!.SolverId=="c");
        Assert.NotEqual(PortfolioStatus.ProvenInfeasible,r.Status);Assert.Equal("c",r.Selected!.Solver.SolverId);
    }
}
