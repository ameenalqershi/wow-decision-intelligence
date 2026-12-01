namespace WowDi.Research.Families;

/// <summary>The seven outcome classes requested for phase 5, ordered by strength. Research-only: the production
/// EvidenceClassifier (src/Verification.Bounds) remains the authority until a shared-contract change is registered.</summary>
public enum Evidence
{
    /// <summary>Returned assignment violates the original model (rejected; never offered as a decision).</summary>
    Invalid=1,
    /// <summary>Feasible only within a numeric tolerance (engine-reported, binary64). Not accepted as a decision.</summary>
    ToleranceFeasible=2,
    /// <summary>Feasible, checked exactly against the original data by an independent verifier.</summary>
    ExactFeasible=3,
    /// <summary>Exactly feasible plus an independently checked bound: gap = |objective - bound| is proven.</summary>
    CertifiedGap=4,
    /// <summary>Exactly feasible and the independently checked bound equals the objective.</summary>
    ProvenOptimal=5,
    /// <summary>Infeasibility proven by an independently checked certificate (not by "no solution found").</summary>
    ProvenInfeasible=6,
    /// <summary>No valid solution found within the resources; says nothing about feasibility.</summary>
    NoSolutionWithinResources=7,
}

public sealed record Outcome(string Family,string Instance,string Strategy,Evidence Evidence,long? Objective,long? Bound,
    double? GapPercent,double Seconds,double? SecondsToFirst,double? SecondsToBest,string Detail)
{
    /// <summary>Classify from facts only: an exact verdict, an independently valid bound (minimisation). Engine claims
    /// (status strings, engine bounds) are deliberately not inputs.</summary>
    public static Outcome Classify(string family,string instance,string strategy,bool found,bool exactValid,long objective,
        long? validBound,double seconds,double? first,double? best,string detail)
    {
        if(!found)return new(family,instance,strategy,Evidence.NoSolutionWithinResources,null,validBound,null,seconds,first,best,detail);
        if(!exactValid)return new(family,instance,strategy,Evidence.Invalid,null,validBound,null,seconds,first,best,detail);
        if(validBound is not {} b)return new(family,instance,strategy,Evidence.ExactFeasible,objective,null,null,seconds,first,best,detail);
        if(b>objective)throw new InvalidOperationException($"bound {b} above verified objective {objective}: bound or verifier is wrong");
        var gap=objective==0?0:100.0*(objective-b)/objective;
        return new(family,instance,strategy,b==objective?Evidence.ProvenOptimal:Evidence.CertifiedGap,objective,b,gap,seconds,first,best,detail);
    }
}
