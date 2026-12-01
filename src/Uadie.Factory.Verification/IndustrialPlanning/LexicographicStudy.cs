using WowDi.Research.Sparse;
namespace WowDi.IndustrialPlanning;

public sealed record LexSource(string Schema,StudyData Model,string[] Objectives);
public sealed record LexProof(string Schema,string SourceSha256,StudyEvidence[] Stages);
public sealed record LexStage(string Goal,Q Value,string Unit);
public sealed record LexVerdict(string Status,LexStage[] Objectives,StudyVerdict? Final=null,Dictionary<string,Q>? Decisions=null);
public sealed record LexRun(string Status,LexProof? Evidence=null,LexVerdict? Verdict=null,string? Reason=null);

public sealed class LexModel
{
    private readonly byte[] raw;
    public string Hash{get;}
    public LexSource Source=>StudyWire.Decode<LexSource>(raw);
    private LexModel(byte[] bytes){raw=bytes;Hash=StudyWire.Hash(bytes);}
    public static LexModel Read(byte[] raw)
    {
        if(raw.Length is <1 or >1048576)throw new StudyException("Lexicographic source size.");
        raw=raw.ToArray();var s=StudyWire.Decode<LexSource>(raw);
        var study=IndustrialStudy.Read(StudyWire.Encode(s.Model));
        var d=s.Model;
        if(s.Schema!="wowdi.industrial-lex/1"||!study.Readiness.CanOptimizeCost||
            d.Planning is not {} p||p.Activities.Length>256||d.Orders.Length>256||
            d.ErpOrigin is not null||d.ScenarioOrigin is not null||
            s.Objectives is not {Length:>=2 and <=8}||s.Objectives.Distinct(StringComparer.Ordinal).Count()!=s.Objectives.Length)
            throw new StudyException("Invalid bounded lexicographic source.");
        for(int i=0;i<s.Objectives.Length;i++)
        {
            var goal=s.Objectives[i];
            if(goal=="min-cost")continue;
            if(goal=="min-net-cost")
            {
                if(d.Orders.Any(o=>o.RevenuePerUnit is null))throw new StudyException("Missing order revenue.");
                if(i<s.Objectives.Length-1&&d.Orders.Any(o=>o.ShortfallPenalty is not null&&(o.MinimumDelivery??0)<o.Quantity))
                    throw new NotSupportedException("Prior net-cost lock requires fixed deliveries.");
                continue;
            }
            if(goal is null||!goal.StartsWith("min-metric:",StringComparison.Ordinal)||
                !(p.Metrics??[]).Any(m=>m.Id==goal["min-metric:".Length..]))
                throw new StudyException("Unknown lexicographic objective.");
        }
        return new(raw);
    }
    // Every next feasible region is restricted by a proved optimum of the preceding one.
    // Monetary locks use the existing exact budget row, including shortage penalties.
    internal static StudyData Lock(StudyData d,string goal,Q optimum,int stage)
    {
        var p=d.Planning!;
        if(goal.StartsWith("min-metric:",StringComparison.Ordinal))
        {
            string id=goal["min-metric:".Length..];
            return d with{Planning=p with{Metrics=p.Metrics!.Select(m=>m.Id==id?m with{Limit=m.Limit is {} cap?Q.Min(cap,optimum):optimum}:m).ToArray()}};
        }
        Q cost=optimum;
        if(goal=="min-net-cost")cost+=d.Orders.Aggregate(Q.Zero,(a,o)=>a+o.Quantity*o.RevenuePerUnit!.Value);
        if(cost<0)throw new StudyException("Invalid monetary lock.");
        var categories=p.Activities.SelectMany(a=>a.Costs?.Keys??Enumerable.Empty<string>()).Concat(
            d.Orders.Any(o=>o.ShortfallPenalty is not null)?new[]{"shortfall"}:Array.Empty<string>()).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if(categories.Length==0)
        {
            if(cost!=0)throw new StudyException("Nonzero cost without expense categories.");
            return d;
        }
        string idBase="lex-lock-"+stage.ToString(System.Globalization.CultureInfo.InvariantCulture),idLock=idBase;
        int suffix=0;
        var budgets=p.Budgets??[];
        while(budgets.Any(b=>b.Id==idLock))idLock=idBase+"-"+(++suffix).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return d with{Planning=p with{Budgets=[..budgets,new(idLock,categories,cost)]}};
    }
}

public static class LexVerifier
{
    public static LexVerdict Replay(LexModel model,LexProof proof,CancellationToken ct=default)
    {
        var s=model.Source;
        if(proof.Schema!="wowdi.industrial-lex-proof/1"||proof.SourceSha256!=model.Hash||
            proof.Stages is not {Length:>0}||proof.Stages.Length>s.Objectives.Length)
            throw new StudyException("Lexicographic evidence scope.");
        var d=s.Model;var values=new List<LexStage>();StudyVerdict? final=null;
        for(int i=0;i<proof.Stages.Length;i++)
        {
            ct.ThrowIfCancellationRequested();
            var p=proof.Stages[i];string goal=s.Objectives[i];
            if(p is null||p.Goal!=goal)throw new StudyException("Incorrect stage order.");
            final=StudyVerifier.Verify(IndustrialStudy.Read(StudyWire.Encode(d)),p,ct);
            if(final.Status=="ProvenInfeasible"&&i==0&&proof.Stages.Length==1)return new("ProvenInfeasible",[],final);
            if(final.Status!="ProvenOptimal"||final.Objective is not {} optimum||final.LowerBound!=optimum)
                throw new StudyException("Every lexicographic stage requires exact optimality.");
            values.Add(new(goal,optimum,final.ObjectiveUnit??d.Currency!));
            if(i+1<s.Objectives.Length)d=LexModel.Lock(d,goal,optimum,i);
        }
        if(values.Count!=s.Objectives.Length)throw new StudyException("Incomplete lexicographic proof.");
        return new("ProvenOptimal",values.ToArray(),final,proof.Stages[^1].Decisions);
    }
}
