using WowDi.Research.Sparse;
namespace WowDi.IndustrialPlanning;

public sealed record WeightedScenario(Q Probability,ScenarioPatch Patch,StudyEvidence Evidence);
public sealed record RiskManifest(string Schema,string BaseSha256,Q Confidence,WeightedScenario[] Scenarios);
public sealed record RiskInterval(Q Lower,Q Upper);
public sealed record RiskCase(string RevisionId,Q Probability,string Status,Q? Objective,Q? LowerBound);
public sealed record RiskAssessment(string Status,string BaseSha256,string? Currency,Q Confidence,Q InfeasibleProbability,
    RiskCase[] Cases,RiskInterval? ExpectedCost=null,RiskInterval? WorstCost=null,RiskInterval? ConditionalTailCost=null);
public static class ScenarioRisk
{
    // Each case has its own optimized plan (perfect recourse). These are exact
    // bounds on scenario optima, NOT a common nonanticipative policy.
    public static RiskAssessment Assess(IndustrialStudy baseline,RiskManifest risk,CancellationToken ct=default)
    {
        Admission.Require(risk.Schema=="wowdi.industrial-risk/1"&&risk.BaseSha256==baseline.SourceSha256&&
            risk.Confidence>=0&&risk.Confidence<1&&risk.Scenarios is {Length:>0 and <=32},"Invalid risk manifest.");
        var cases=new List<RiskCase>();var revisions=new HashSet<string>();Q mass=0,infeasible=0;
        foreach(var entry in risk.Scenarios)
        {
            ct.ThrowIfCancellationRequested();
            Admission.Require(entry is not null&&entry.Probability>0&&entry.Probability<=1&&entry.Patch is not null&&entry.Evidence is not null,"Invalid weighted scenario.");
            var e=entry!;
            Admission.Require(revisions.Add(e.Patch!.RevisionId)&&e.Evidence!.Goal=="min-cost","Repeated risk revision or wrong objective.");
            mass+=e.Probability;
            var source=IndustrialStudy.Read(StudyScenarios.Apply(baseline,e.Patch!,ct));
            var verdict=StudyVerifier.Verify(source,e.Evidence!,ct);
            if(verdict.Status=="ProvenInfeasible")infeasible+=e.Probability;
            else Admission.Require(verdict.Status is "ProvenOptimal" or "CertifiedGap"&&verdict.Objective is not null&&verdict.LowerBound is not null,"Scenario has no certified cost interval.");
            cases.Add(new(source.Data.RevisionId,e.Probability,verdict.Status,verdict.Objective,verdict.LowerBound));
        }
        Admission.Require(mass==1,"Scenario probabilities must sum exactly to one.");
        if(infeasible>0)return new("InfeasibleScenarios",baseline.SourceSha256,baseline.Data.Currency,risk.Confidence,infeasible,cases.ToArray());
        Q Expected(Func<RiskCase,Q> value){Q sum=0;foreach(var c in cases)sum+=c.Probability*value(c);return sum;}
        Q Tail(Func<RiskCase,Q> value)
        {
            Q remaining=1-risk.Confidence,sum=0;
            foreach(var c in cases.OrderByDescending(value))
            {
                Q take=Q.Min(remaining,c.Probability);sum+=take*value(c);remaining-=take;if(remaining==0)break;
            }
            return sum/(1-risk.Confidence);
        }
        Q L(RiskCase c)=>c.LowerBound!.Value;
        Q U(RiskCase c)=>c.Objective!.Value;
        return new("AssessedPerfectRecourse",baseline.SourceSha256,baseline.Data.Currency,risk.Confidence,0,cases.ToArray(),
            new(Expected(L),Expected(U)),new(cases.Max(L),cases.Max(U)),new(Tail(L),Tail(U)));
    }
}
