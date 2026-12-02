using System.Text.Json;
using System.Text.Json.Serialization;
using WowDi.Research.Families;

namespace WowDi.Research.Engine;

/// <summary>RESEARCH / TEST CONTRACT (wowdi.engine.request/1). Not a production API and not registered in planning: it
/// exists so the standalone engine can be exercised end to end and later mapped onto the team's agreed contracts
/// (UDIR, Factory source admission, Solver.Contracts). Every request is answered with a recommendation that requires
/// human review; nothing is executed.</summary>
public sealed record DecisionRequest(string Contract,string RequestId,string Family,EnginePolicy Policy,JsonElement Data,DataManifest? Manifest=null);

/// <summary>AllowAssumptions / AllowOutliers must be set explicitly by the requester; by default assumption-based critical
/// tables and implausible outliers are rejected.</summary>
public sealed record EnginePolicy(RequiredEvidence RequiredEvidence=RequiredEvidence.ExactFeasible,double BudgetSeconds=30,int Cores=1,int MemoryMb=1024,
    bool AllowAssumptions=false,bool AllowOutliers=false,bool RequireIsolation=false);

/// <summary>The eight outcome classes required for phase 6 (seven verified-fact classes + out of scope).</summary>
public enum Verdict
{
    Invalid=1,ToleranceFeasible=2,ExactFeasible=3,CertifiedGap=4,ProvenOptimal=5,ProvenInfeasible=6,NoSolutionWithinResources=7,OutOfScope=8,
    /// <summary>Request-level: the input was rejected by validation before any modelling (not a mathematical outcome).</summary>
    InputRejected=9,
}

public sealed record StageTimes(double ValidateMs,double SelectMs,double BuildMs,double SolveMs,double VerifyMs,double BoundMs,double StoreMs)
{
    public double TotalMs=>ValidateMs+SelectMs+BuildMs+SolveMs+VerifyMs+BoundMs+StoreMs;
}

public sealed record DecisionResult(
    string RequestId,string Family,Verdict Verdict,bool InputAccepted,IReadOnlyList<string> Rejections,
    string? Strategy,string? Plan,long? Objective,long? Bound,double? GapPercent,string? BoundMethod,
    bool MeetsRequiredEvidence,string StopRule,StageTimes Times,ProvenanceSummary? Provenance,
    IReadOnlyList<string> Artifacts,string Recommendation)
{
    /// <summary>Always true: the engine proposes, people decide (existing WOW DI architecture).</summary>
    public bool RequiresHumanReview=>true;
}

public sealed record ProvenanceSummary(int Actual,int Forecast,int Assumption)
{
    public double ForecastShare=>Actual+Forecast+Assumption==0?0:(double)(Forecast+Assumption)/(Actual+Forecast+Assumption);
}

public static class Json
{
    public static readonly JsonSerializerOptions Options=new()
    {
        PropertyNamingPolicy=JsonNamingPolicy.CamelCase,WriteIndented=true,
        Converters={new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)},
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
        NumberHandling=JsonNumberHandling.Strict,
        AllowDuplicateProperties=false,   // a duplicated field/record is a contradiction, never 'last one wins'
    };
}
