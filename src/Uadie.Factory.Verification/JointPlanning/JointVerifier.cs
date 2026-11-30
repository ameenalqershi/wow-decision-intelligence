using WowDi.IndustrialPlanning;
using WowDi.PreciseScheduling;
using WowDi.Research.Sparse;
namespace WowDi.JointPlanning;

public sealed record BatchLink(string Activity,string Job);
public sealed record JointSource(string Schema,StudyData Planning,ScheduleSource Scheduling,BatchLink[] Links,Q ScheduleCashScale);
public sealed record JointLeaf(int Mask,StudyEvidence Planning,ScheduleProof? Schedule=null);
public sealed record JointProof(string Schema,string SourceSha256,JointLeaf[] Leaves);
public sealed record JointVerdict(string Status,Q? Objective,Q? Bound,int? SelectedMask,int CheckedSubsets,
    StudyEvidence? Plan=null,ScheduleProof? Schedule=null,Q? PlanningCost=null,Q? SchedulingCost=null,ConditionForecast[]? ConditionForecasts=null);
public sealed record JointRun(string Status,JointProof? Evidence=null,JointVerdict? Verdict=null,string? Reason=null);

public sealed class JointModel
{
    private readonly byte[] raw;
    public string Hash {get;}
    public JointSource Source=>StudyWire.Decode<JointSource>(raw);
    public int Count {get;}
    private JointModel(byte[] bytes,int count){raw=bytes;Hash=StudyWire.Hash(bytes);Count=count;}
    public static JointModel Read(byte[] bytes)
    {
        if(bytes.Length is <1 or >1048576)throw new StudyException("Joint source size.");
        bytes=bytes.ToArray();var m=StudyWire.Decode<JointSource>(bytes);
        void Need(bool b,string why){if(!b)throw new StudyException(why);}
        Need(m.Schema=="wowdi.joint-production/1"&&m.ScheduleCashScale>0,"Invalid joint profile or cash scale.");
        var p=IndustrialStudy.Read(StudyWire.Encode(m.Planning));
        var schedule=AdmittedSchedule.Read(StudyWire.Encode(m.Scheduling)).Source;
        var d=m.Planning;var plan=d.Planning;
        Need(p.Readiness.CanOptimizeCost&&plan is not null&&d.Currency==schedule.Currency&&d.TenantId==schedule.TenantId&&
            d.ModelId==schedule.ModelId&&d.RevisionId==schedule.RevisionId,"Joint identity/cost data mismatch.");
        Need(d.ErpOrigin is null&&d.ScenarioOrigin is null&&d.Lots is null&&(plan!.Budgets?.Length??0)==0&&(plan.Metrics?.Length??0)==0&&schedule.Decompose!=true,
            "Joint profile does not admit derived lineage, lots, metrics or budgets.");
        var day=DateOnly.FromDateTime(schedule.Origin.UtcDateTime);
        Need(schedule.Origin.TimeOfDay==TimeSpan.Zero&&d.Orders.All(o=>o.Day==day)&&plan!.Activities.Length<=64&&d.Orders.Length<=64&&
            (plan.Capacities??[]).All(c=>c.Day==day),"Joint profile requires one UTC day.");
        Need(schedule.Objectives.SequenceEqual(new[]{"cash"})&&schedule.Jobs.All(j=>j.Predecessors.Length==0)&&
            schedule.Jobs.Any(j=>j.Kind=="maintenance"),"Joint profile requires cash objective, no precedence and a mandatory maintenance job.");
        Need(m.Links is {Length:>0 and <=6}&&m.Links.All(l=>l is not null)&&
            m.Links.Select(l=>l.Activity).Distinct().Count()==m.Links.Length&&m.Links.Select(l=>l.Job).Distinct().Count()==m.Links.Length,"Invalid batch links.");
        var activities=plan!.Activities;
        Need(activities.All(a=>a.Day==day&&a.Flows.All(f=>f.Day==day)&&
            (a.Uses??[]).All(u=>u.Day==day)&&
            (a.Kind=="production"?a.Integer&&a.Minimum==0&&a.Maximum==1:
                !a.Integer&&a.Kind is "purchase" or "opening" or "closing" or "disposal")),"Unsupported daily activity in joint profile.");
        Need(activities.Where(a=>a.Kind=="production").Select(a=>a.Id).ToHashSet().SetEquals(m.Links.Select(l=>l.Activity))&&
            schedule.Jobs.Where(j=>j.Kind=="production").Select(j=>j.Id).ToHashSet().SetEquals(m.Links.Select(l=>l.Job)),"Every production batch and job must be linked exactly once.");
        // No same-day dependency on manufactured output: all inputs are available before execution,
        // all production outputs, order deliveries and closing/disposal are accounted for at day end.
        var inputs=activities.Where(a=>a.Kind=="production").SelectMany(a=>a.Flows).Where(f=>f.Amount<0).Select(Keys.Material).ToHashSet();
        var outputs=activities.Where(a=>a.Kind=="production").SelectMany(a=>a.Flows).Where(f=>f.Amount>0).Select(Keys.Material).ToHashSet();
        Need(!inputs.Overlaps(outputs),"Multi-stage intra-day material dependencies not admitted.");
        Need(activities.Where(a=>a.Kind!="production").All(a=>a.Flows.All(f=>a.Kind is "purchase" or "opening"?f.Amount>0:f.Amount<0)),"Unsupported source/sink direction.");
        long count=1;
        foreach(var j in schedule.Jobs)
        {
            long choices=0;long workers=schedule.Workers.Count(w=>w.Skills.Contains(j.Skill));
            foreach(var a in j.Alternatives)if(j.Deadline-j.Release>=a.Seconds)choices+=workers*((j.Deadline-j.Release-a.Seconds)/schedule.TickSeconds+1);
            long factor=Math.Max(1,choices)+(j.Kind=="production"?1:0);
            if(count>250000/factor)throw new NotSupportedException("Joint Cartesian replay budget.");
            count*=factor;
        }
        return new(bytes,1<<m.Links.Length);
    }
    public (IndustrialStudy Plan,AdmittedSchedule Schedule) Subproblem(int mask)
    {
        if(mask<0||mask>=Count)throw new StudyException("Invalid subset.");
        var m=Source;
        var fixedBatches=m.Links.Select((l,i)=>(l.Activity,Value:(Q)((mask>>i)&1))).ToDictionary(x=>x.Activity,x=>x.Value,StringComparer.Ordinal);
        var p=m.Planning.Planning!;
        var plan=m.Planning with{Planning=p with{Activities=p.Activities.Select(a=>fixedBatches.TryGetValue(a.Id,out var x)?a with{Minimum=x,Maximum=x}:a).ToArray()}};
        var chosen=m.Links.Where((l,i)=>(mask&(1<<i))!=0).Select(l=>l.Job).ToHashSet(StringComparer.Ordinal);
        var jobs=m.Scheduling.Jobs.Where(j=>j.Kind=="maintenance"||chosen.Contains(j.Id)).ToArray();
        var families=jobs.Select(j=>j.Family).Concat(AdmittedSchedule.Read(StudyWire.Encode(m.Scheduling)).Source.Jobs.Where(j=>j.Kind=="maintenance").Select(j=>j.Family)).Concat(m.Scheduling.Machines.Select(x=>x.InitialFamily)).ToHashSet(StringComparer.Ordinal);
        var s=m.Scheduling with{Jobs=jobs,Setups=m.Scheduling.Setups.Where(t=>families.Contains(t.From)&&families.Contains(t.To)).ToArray()};
        return(IndustrialStudy.Read(StudyWire.Encode(plan)),AdmittedSchedule.Read(StudyWire.Encode(s)));
    }
}
public static class JointVerifier
{
    public static JointVerdict Replay(JointModel model,JointProof proof,CancellationToken ct=default)
    {
        var choices=ReplayAll(model,proof,ct);
        JointVerdict? best=null;
        foreach(var choice in choices)if(choice is not null&&(best is null||choice.Objective<best.Objective))best=choice;
        return best??new("ProvenInfeasible",null,null,null,model.Count);
    }
    internal static JointVerdict?[] ReplayAll(JointModel model,JointProof proof,CancellationToken ct)
    {
        if(proof.Schema!="wowdi.joint-production-proof/1"||proof.SourceSha256!=model.Hash||proof.Leaves is null||proof.Leaves.Length!=model.Count)
            throw new StudyException("Joint proof scope or coverage.");
        var choices=new JointVerdict?[model.Count];var source=model.Source;
        for(int mask=0;mask<model.Count;mask++)
        {
            ct.ThrowIfCancellationRequested();
            var leaf=proof.Leaves[mask];
            if(leaf is null||leaf.Mask!=mask||leaf.Planning is null)throw new StudyException("Missing or unordered joint leaf.");
            var (plan,schedule)=model.Subproblem(mask);
            var p=StudyVerifier.Verify(plan,leaf.Planning,ct);
            if(leaf.Planning.Goal!="min-cost")throw new StudyException("Incorrect joint objective.");
            if(p.Status=="ProvenInfeasible"){if(leaf.Schedule is not null)throw new StudyException("Unexpected schedule proof.");continue;}
            if(p.Status!="ProvenOptimal"||p.Objective is not {} cost||leaf.Schedule is null)throw new StudyException("Incomplete joint proof.");
            var s=ScheduleVerifier.Replay(schedule,leaf.Schedule,ct);
            if(s.Status=="ProvenInfeasible")continue;
            if(s.Status!="ProvenOptimal"||s.Objective is not {Length:1})throw new StudyException("Unproved schedule.");
            Q scheduling=source.ScheduleCashScale*s.Objective[0];
            Q z=cost+scheduling;
            choices[mask]=new("ProvenOptimal",z,z,mask,model.Count,leaf.Planning,leaf.Schedule,cost,scheduling,s.ConditionForecasts);
        }
        return choices;
    }
}
