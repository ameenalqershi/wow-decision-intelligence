namespace WowDi.Research.Families;

/// <summary>Strength of evidence a decision must carry (customer / review policy).</summary>
public enum RequiredEvidence{ExactFeasible=3,CertifiedGap=4,ProvenOptimal=5}

public sealed record ProblemFeatures(string Family,string Shape,int Variables,int Constraints,long Nonzeros,double IntegerFraction,
    bool Decomposable,double BudgetSeconds,int Cores,RequiredEvidence Required);

public sealed record Step(string Strategy,double BudgetFraction,string? WarmStartFrom=null);

/// <summary>Plan = which strategies, how the budget is split, single or parallel, which proof route, or abstention.
/// The stop rule is always ProofOnly: an engine's optimality claim never ends the run by itself.</summary>
public sealed record Plan(IReadOnlyList<Step> Steps,bool Parallel,string ProofRoute,bool Abstain,string Reason)
{
    public const string StopRule="ProofOnly";
}

/// <summary>Adaptive selection, phase 5. Layer 1: deterministic rules from measured evidence (phases 4-5). Layer 2: a
/// per-(family, shape) history table, used only when it holds enough independent observations, choosing the strategy
/// with the lowest mean relative regret. No GPU, no external service; every input is a measured, verified result.</summary>
public sealed class Selector
{
    public sealed record Observation(string Family,string Shape,string Instance,string Strategy,int Seed,long VerifiedObjective);

    private readonly Dictionary<(string,string),Dictionary<string,(double Sum,int N)>> _table=new();
    public int MinObservations {get;init;}=6;

    /// <summary>Train on verified observations only (minimisation). Regret = (obj - best obj of the same instance and
    /// seed among the strategies observed) / best.</summary>
    public void Train(IEnumerable<Observation> obs)
    {
        foreach(var g in obs.GroupBy(o=>(o.Family,o.Shape,o.Instance,o.Seed)))
        {
            var best=g.Min(o=>o.VerifiedObjective);if(best<=0)continue;
            foreach(var key in new[]{(g.Key.Family,g.Key.Shape),(g.Key.Family,"*")})   // shape-specific and family-level
            {
                if(!_table.TryGetValue(key,out var row))_table[key]=row=new();
                foreach(var o in g){var r=(o.VerifiedObjective-best)/(double)best;row[o.Strategy]=row.TryGetValue(o.Strategy,out var a)?(a.Sum+r,a.N+1):(r,1);}
            }
        }
    }

    public string? Learned(string family,string shape,IReadOnlyCollection<string> candidates)
    {
        foreach(var key in new[]{(family,shape),(family,"*")})   // unseen shape: fall back to the family-level history
        {
            if(!_table.TryGetValue(key,out var row))continue;
            var ok=row.Where(kv=>candidates.Contains(kv.Key)&&kv.Value.N>=MinObservations).ToList();
            if(ok.Count>0)return ok.OrderBy(kv=>kv.Value.Sum/kv.Value.N).ThenBy(kv=>kv.Key,StringComparer.Ordinal).First().Key;
        }
        return null;
    }

    public Plan Decide(ProblemFeatures f)
    {
        switch(f.Family)
        {
            case "lp":
                return new([new("highs",0.6),new("soplex-exact",0.4,"highs")],false,"soplex+safe-bound",false,
                    "LP: HiGHS proposes, SoPlex exact + safe bound prove (9/9 Netlib proven, phase 4)");
            case "flowshop":
            {
                // rule: IG dominates CP-SAT alone at equal budget; the hybrid only matters when a proof is required
                var learned=Learned(f.Family,f.Shape,["neh+iterated-greedy","hybrid IG/2+CP-SAT/2","cp-sat equal wall"]);
                var first=learned??"neh+iterated-greedy";
                if(f.Required==RequiredEvidence.ProvenOptimal)
                    return new([new("neh+iterated-greedy",0.5),new("cp-sat (warm start)",0.5,"neh+iterated-greedy")],false,"two-machine-bound",false,
                        "proof required: the only accepted proof is our bound meeting a verified makespan; CP-SAT optimality is a claim");
                return new([new(first,1.0)],false,"two-machine-bound",false,learned is null?"rule: IG best at equal budget":"history: lowest mean regret");
            }
            case "vrptw":
                if(f.Required>RequiredEvidence.ExactFeasible)
                    return new([],false,"none",true,"no independent VRPTW bound available yet: cannot deliver a certified gap or proof -> abstain");
                return new([new(Learned(f.Family,f.Shape,["alns","ortools-routing-gls"])??"alns",1.0)],false,"none",false,"ALNS best at equal budget (rule) unless history says otherwise");
            case "lot-sizing":
                return new([new("lagrangian",1.0)],false,"lagrangian-potentials",false,
                    "capacitated lot sizing: Lagrangian with exact certified bound, gap <= 0.081% up to 10M nonzeros (phase 4)");
            default:   // general MIP
                if(f.Required==RequiredEvidence.ProvenOptimal&&f.Nonzeros<=5_000)
                    return new([new("highs-mip",0.3),new("scip-exact+vipr",0.7,"highs-mip")],false,"vipr+model-crosscheck",false,
                        "small MIP with proof required: SCIP exact + VIPR (5/19 MIPLIB proven, all <= 1,315 nonzeros, phase 4)");
                if(f.Required==RequiredEvidence.ProvenOptimal)
                    return new([],false,"none",true,"proof required but no route has proven a MIP of this size -> abstain (do not claim)");
                if(f.Decomposable)
                    return new([new("lagrangian",1.0)],false,"lagrangian-potentials",false,"decomposable coupling detected");
                return new([new("highs-mip",f.Cores>=2?0.5:1.0),..(f.Cores>=2?new[]{new Step("cp-sat",0.5)}:[])],f.Cores>=2,"safe-bound",false,
                    "general MIP: HiGHS (and CP-SAT when 2+ cores) with journaled incumbents; exact repair + safe bound gap");
        }
    }
}
