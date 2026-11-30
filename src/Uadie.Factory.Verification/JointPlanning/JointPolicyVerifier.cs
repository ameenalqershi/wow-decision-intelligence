using WowDi.IndustrialPlanning;
using WowDi.Research.Sparse;
namespace WowDi.JointPlanning;

public sealed record JointScenario(string Id,Q Probability,JointSource Model,string[]? InformationPath=null);
public sealed record JointPolicySource(string Schema,string Objective,JointScenario[] Scenarios,int[]? DecisionStages=null,Q? Confidence=null);
public sealed record JointScenarioProof(string Id,JointProof Proof);
public sealed record JointPolicyProof(string Schema,string SourceSha256,JointScenarioProof[] Scenarios);
public sealed record PolicyRecourse(string Scenario,Q Probability,Q Cost,JointVerdict Decision);
public sealed record InformationDecision(int Stage,string[] Path,int DecisionMask,int SelectedBits);
public sealed record JointPolicyVerdict(string Status,Q? Objective,Q? Bound,int? SharedMask,Q? ExpectedCost,Q? WorstCost,
    Q? PerfectInformationCost,Q? InformationValue,int CheckedMasks,PolicyRecourse[]? Recourse=null,InformationDecision[]? InformationDecisions=null,Q? Confidence=null,Q? ConditionalTailCost=null,long? Evaluations=null);
public sealed record JointPolicyRun(string Status,JointPolicyProof? Evidence=null,JointPolicyVerdict? Verdict=null,string? Reason=null);

public sealed class JointPolicyModel
{
    private readonly byte[] raw;
    public JointPolicySource Source=>StudyWire.Decode<JointPolicySource>(raw);
    public string Hash{get;}
    public int Count{get;}
    private JointPolicyModel(byte[] source,int count){raw=source;Hash=StudyWire.Hash(raw);Count=count;}
    public static JointPolicyModel Read(byte[] bytes)
    {
        if(bytes.Length is <1 or >1048576)throw new StudyException("Policy source size.");
        bytes=bytes.ToArray();var s=StudyWire.Decode<JointPolicySource>(bytes);
        if(s.Schema!="wowdi.joint-policy/1"||s.Objective is not ("expected-cost" or "worst-cost" or "cvar-cost")||
            s.Scenarios is not {Length:>=2 and <=8}||s.Scenarios.Any(x=>x is null||string.IsNullOrWhiteSpace(x.Id)||x.Id.Length>160||x.Probability<=0)||
            s.Scenarios.Select(x=>x.Id).Distinct(StringComparer.Ordinal).Count()!=s.Scenarios.Length||
            s.Scenarios.Aggregate(Q.Zero,(a,x)=>a+x.Probability)!=1)throw new StudyException("Invalid scenario probabilities or identity.");
        var first=JointModel.Read(StudyWire.Encode(s.Scenarios[0].Model));
        var baseline=first.Source;
        InformationPolicy.Validate(s,baseline.Links.Length);
        if(first.Count*s.Scenarios.Length>128)throw new NotSupportedException("Joint policy subset budget.");
        var revisions=new HashSet<string>(StringComparer.Ordinal);
        foreach(var scenario in s.Scenarios)
        {
            var m=JointModel.Read(StudyWire.Encode(scenario.Model)).Source;
            if(m.Planning.TenantId!=baseline.Planning.TenantId||m.Planning.ModelId!=baseline.Planning.ModelId||
                m.Planning.Currency!=baseline.Planning.Currency||m.Scheduling.Origin!=baseline.Scheduling.Origin||
                !revisions.Add(m.Planning.RevisionId)||!m.Links.SequenceEqual(baseline.Links))
                throw new StudyException("Shared decision identity or scope mismatch.");
            foreach(var link in m.Links)
            {
                // A first-stage binary selects the same physical batch, not a renamed or resized batch.
                var a=baseline.Planning.Planning!.Activities.Single(x=>x.Id==link.Activity);
                var b=m.Planning.Planning!.Activities.Single(x=>x.Id==link.Activity);
                if(!StudyWire.Encode(a).AsSpan().SequenceEqual(StudyWire.Encode(b)))
                    throw new StudyException("Shared batch semantics changed.");
            }
        }
        return new(bytes,first.Count);
    }
}
public static class JointPolicyVerifier
{
    public static JointPolicyVerdict Replay(JointPolicyModel model,JointPolicyProof proof,CancellationToken ct=default)
    {
        var s=model.Source;
        if(proof.Schema!="wowdi.joint-policy-proof/1"||proof.SourceSha256!=model.Hash||proof.Scenarios is null||
            proof.Scenarios.Length!=s.Scenarios.Length)throw new StudyException("Policy proof scope.");
        var all=new JointVerdict?[s.Scenarios.Length][];
        Q perfect=0;bool perfectKnown=true;
        for(int i=0;i<all.Length;i++)
        {
            ct.ThrowIfCancellationRequested();
            var scenario=s.Scenarios[i];var witness=proof.Scenarios[i];
            if(witness is null||witness.Id!=scenario.Id||witness.Proof is null)throw new StudyException("Missing scenario proof.");
            all[i]=JointVerifier.ReplayAll(JointModel.Read(StudyWire.Encode(scenario.Model)),witness.Proof,ct);
            var costs=all[i].Where(v=>v is not null).Select(v=>v!.Objective!.Value).ToArray();
            if(costs.Length==0)perfectKnown=false;else perfect+=scenario.Probability*costs.Min();
        }
        if(s.DecisionStages is not null||s.Objective=="cvar-cost")
            return InformationPolicy.Optimize(s,all,model.Count,perfectKnown?perfect:null,ct);
        JointPolicyVerdict? best=null;
        for(int mask=0;mask<model.Count;mask++)
        {
            ct.ThrowIfCancellationRequested();
            if(all.Any(v=>v[mask] is null))continue;
            var recourse=s.Scenarios.Select((x,i)=>new PolicyRecourse(x.Id,x.Probability,all[i][mask]!.Objective!.Value,all[i][mask]!)).ToArray();
            Q expected=recourse.Aggregate(Q.Zero,(a,x)=>a+x.Probability*x.Cost);
            Q worst=recourse.Max(x=>x.Cost);
            Q value=s.Objective=="expected-cost"?expected:worst;
            if(best is null||value<best.Objective)
                best=new("ProvenOptimal",value,value,mask,expected,worst,perfectKnown?perfect:null,perfectKnown?expected-perfect:null,model.Count,recourse);
        }
        return best??new("ProvenInfeasible",null,null,null,null,null,perfectKnown?perfect:null,null,model.Count);
    }
}
