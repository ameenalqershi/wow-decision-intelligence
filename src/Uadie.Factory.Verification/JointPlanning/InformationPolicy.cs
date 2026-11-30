using WowDi.IndustrialPlanning;
using WowDi.Research.Sparse;
namespace WowDi.JointPlanning;

// Exact finite information tree. A bit is committed once at its declared
// stage, for all leaves with the same observation prefix. Scenario-specific
// purchasing/scheduling remains final recourse; this is not arbitrary stochastic programming.
internal static class InformationPolicy
{
    internal static void Validate(JointPolicySource s,int links)
    {
        if(s.Objective=="cvar-cost")
        {
            if(s.Confidence is not {} a||a<0||a>=1)throw new StudyException("CVaR requires confidence in [0,1).");
        }
        else if(s.Confidence is not null)throw new StudyException("Confidence is only admitted for cvar-cost.");
        if(s.DecisionStages is null)
        {
            if(s.Scenarios.Any(x=>x.InformationPath is not null))throw new StudyException("Observation paths require declared decision stages.");
            return;
        }
        var stages=s.DecisionStages;
        if(stages.Length!=links||stages.Any(x=>x is <0 or >3))throw new StudyException("Expected one decision stage (0..3) per batch link.");
        int last=stages.Max();
        foreach(var scenario in s.Scenarios)
        {
            if(scenario.InformationPath is not {} path||path.Length!=last||
                path.Any(x=>string.IsNullOrWhiteSpace(x)||x.Length>160||x.Trim()!=x||x.Any(char.IsControl)))
                throw new StudyException("Expected an observation label at each declared information stage.");
        }
    }
    private sealed record Choice(Q Value,int[] Masks,InformationDecision[] Decisions);
    internal static JointPolicyVerdict Optimize(JointPolicySource s,JointVerdict?[][] all,int count,Q? perfect,CancellationToken ct)
    {
        var stages=s.DecisionStages??new int[System.Numerics.BitOperations.Log2((uint)count)];
        int last=stages.Max();int[] stageMasks=new int[last+1];
        for(int i=0;i<stages.Length;i++)stageMasks[stages[i]]|=1<<i;
        string Label(int scenario,int stage)=>s.Scenarios[scenario].InformationPath![stage-1];
        long evaluations=0;
        Choice? SolveNode(int[] leaves,int stage,int inherited,string[] path,Q? threshold)
        {
            ct.ThrowIfCancellationRequested();
            Choice? best=null;
            int bits=stageMasks[stage];
            for(int selected=0;selected<count;selected++)
            {
                if((selected&~bits)!=0)continue;
                ct.ThrowIfCancellationRequested();
                if(++evaluations>2_000_000)throw new NotSupportedException("Information tree evaluation budget.");
                int mask=inherited|selected;
                var chosen=new int[all.Length];Array.Fill(chosen,-1);
                var decisions=new List<InformationDecision>{new(stage,path,bits,selected)};
                Q value=0;bool feasible=true;
                if(stage==last)
                {
                    foreach(int i in leaves)
                    {
                        if(all[i][mask]?.Objective is not {} cost){feasible=false;break;}
                        chosen[i]=mask;
                        if(threshold is {} t)value+=s.Scenarios[i].Probability*Q.Max(0,cost-t);
                        else if(s.Objective=="worst-cost")value=Q.Max(value,cost);
                        else value+=s.Scenarios[i].Probability*cost;
                    }
                }
                else
                {
                    foreach(var group in leaves.GroupBy(i=>Label(i,stage+1),StringComparer.Ordinal).OrderBy(g=>g.Key,StringComparer.Ordinal))
                    {
                        var c=SolveNode(group.ToArray(),stage+1,mask,[..path,group.Key],threshold);
                        if(c is null){feasible=false;break;}
                        for(int i=0;i<chosen.Length;i++)if(c.Masks[i]>=0)chosen[i]=c.Masks[i];
                        decisions.AddRange(c.Decisions);
                        value=s.Objective=="worst-cost"?Q.Max(value,c.Value):value+c.Value;
                    }
                }
                if(feasible&&(best is null||value<best.Value))best=new(value,chosen,decisions.ToArray());
            }
            return best;
        }
        var indices=Enumerable.Range(0,all.Length).ToArray();
        Choice? optimum=null;
        if(s.Objective=="cvar-cost")
        {
            // min_t [t+ E(max(cost-t,0))/(1-alpha)]. An optimum t is
            // among the finite attainable scenario costs. For fixed t,
            // weighted excess is additive and monotone in each recourse cost.
            foreach(Q threshold in all.SelectMany(a=>a).Where(v=>v is not null).Select(v=>v!.Objective!.Value).Distinct().Order())
            {
                ct.ThrowIfCancellationRequested();
                var c=SolveNode(indices,0,0,[],threshold);
                if(c is null)continue;
                Q objective=threshold+c.Value/(1-s.Confidence!.Value);
                if(optimum is null||objective<optimum.Value)optimum=c with{Value=objective};
            }
        }
        else optimum=SolveNode(indices,0,0,[],null);
        if(optimum is null)return new("ProvenInfeasible",null,null,null,null,null,perfect,null,count,Evaluations:evaluations);
        var recourse=indices.Select(i=>new PolicyRecourse(s.Scenarios[i].Id,s.Scenarios[i].Probability,
            all[i][optimum.Masks[i]]!.Objective!.Value,all[i][optimum.Masks[i]]!)).ToArray();
        // Independently check the resulting mask compatibility pairwise.
        foreach(int i in indices)foreach(int j in indices)for(int bit=0;bit<stages.Length;bit++)
        {
            int stage=stages[bit];
            bool same=stage==0||s.Scenarios[i].InformationPath!.Take(stage).SequenceEqual(s.Scenarios[j].InformationPath!.Take(stage));
            if(same&&((optimum.Masks[i]^optimum.Masks[j])&(1<<bit))!=0)throw new StudyException("Nonanticipativity failed.");
        }
        Q expected=recourse.Aggregate(Q.Zero,(a,x)=>a+x.Probability*x.Cost),worst=recourse.Max(x=>x.Cost);
        Q? tail=null;
        if(s.Confidence is {} confidence)
        {
            Q remaining=1-confidence,sum=0;
            foreach(var r in recourse.OrderByDescending(r=>r.Cost))
            {
                Q take=Q.Min(remaining,r.Probability);sum+=take*r.Cost;remaining-=take;
                if(remaining==0)break;
            }
            tail=sum/(1-confidence);
        }
        Q actual=s.Objective switch{"worst-cost"=>worst,"cvar-cost"=>tail!.Value,_=>expected};
        if(actual!=optimum.Value)throw new StudyException("Information policy objective replay mismatch.");
        return new("ProvenOptimal",actual,actual,last==0?optimum.Masks[0]:null,expected,worst,perfect,perfect is {} pi?expected-pi:null,
            count,recourse,optimum.Decisions,s.Confidence,tail,evaluations);
    }
}
