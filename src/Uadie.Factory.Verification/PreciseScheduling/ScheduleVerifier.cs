using WowDi.IndustrialPlanning;

namespace WowDi.PreciseScheduling;

// Independent exhaustive Cartesian replay. It does not invoke the solver, its
// branching order or its pruning. Every admitted grid assignment is considered.
public static class ScheduleVerifier
{
    public static ScheduleVerdict Replay(AdmittedSchedule admitted,ScheduleProof proof,CancellationToken ct=default)
    {
        var m=admitted.Source;
        var forecasts=CheckMaintenance(admitted.Original,m);
        if(proof.Schema!="wowdi.precise-schedule-proof/1"||proof.SourceSha256!=admitted.Hash||proof.TenantId!=m.TenantId||
            proof.ModelId!=m.ModelId||proof.RevisionId!=m.RevisionId||proof.Placements is null||
            proof.Status is not ("ProvenOptimal" or "ProvenInfeasible"))
            throw new StudyException("Schedule evidence scope.");
        long[]? incumbent=null;
        if(proof.Status=="ProvenOptimal")
        {
            incumbent=Evaluate(m,proof.Placements);
            if(incumbent is null||proof.Objective is null||!incumbent.SequenceEqual(proof.Objective))throw new StudyException("Invalid schedule witness.");
        }
        else if(proof.Placements.Length!=0||proof.Objective is not null)throw new StudyException("Invalid infeasibility witness.");
        var parts=ScheduleComponents.Partition(m);ScheduleComponents.ValidatePartition(m,parts);
        long checkedCount=0;long[]? best=new long[m.Objectives.Length];
        foreach(var part in parts)
        {
        var chosen=new Placement[part.Jobs.Length];long[]? local=null;
        void Walk(int i)
        {
            ct.ThrowIfCancellationRequested();
            if(i==chosen.Length)
            {
                if(++checkedCount>AdmittedSchedule.MaxAssignments)throw new NotSupportedException("Schedule replay budget.");
                var score=Evaluate(part,chosen);
                if(score is not null&&(local is null||Compare(score,local)<0))local=score;
                return;
            }
            var j=part.Jobs[i];
            foreach(var a in j.Alternatives)
            foreach(var w in part.Workers)
            {
                if(!w.Skills.Contains(j.Skill))continue;
                for(int t=j.Release;t<=j.Deadline-a.Seconds;t+=m.TickSeconds)
                {chosen[i]=new(j.Id,a.Machine,w.Id,t);Walk(i+1);}
            }
        }
        Walk(0);
        if(local is null)best=null;
        else if(best is not null)for(int i=0;i<best.Length;i++)best[i]=checked(best[i]+local[i]);
        }
        if(best is null?incumbent is not null:incumbent is null||!best.SequenceEqual(incumbent))throw new StudyException("Schedule optimum or infeasibility not independently established.");
        return new(proof.Status,m.Objectives,best,best,checkedCount,forecasts.Length==0?null:forecasts,m.Decompose==true?parts.Length:null);
    }
    // Independent ordinal reconstruction of the calendar obligations. Check
    // every generated job against the original policy, not a producer claim.
    private static ConditionForecast[] CheckMaintenance(ScheduleSource original,ScheduleSource expanded)
    {
        var derived=expanded.Jobs.Skip(original.Jobs.Length).ToDictionary(j=>j.Id,StringComparer.Ordinal);
        foreach(var p in original.MaintenancePolicies??[])
        {
            int count=p.FirstDue>original.HorizonSeconds?0:1+(original.HorizonSeconds-p.FirstDue)/p.IntervalSeconds;
            for(int i=0;i<count;i++)
            {
                int due=checked(p.FirstDue+i*p.IntervalSeconds);
                string id="maintenance:"+p.Id+":"+due.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if(!derived.Remove(id,out var j)||j.Kind!="maintenance"||j.Family!=p.Family||j.Skill!=p.Skill||j.Release!=Math.Max(0,due-p.LeadSeconds)||
                    j.Due!=due||j.Deadline!=due||j.Weight!=0||j.Predecessors.Length!=0||j.Alternatives.Length!=1||
                    j.Alternatives[0]!=new Alternative(p.Machine,p.DurationSeconds,p.Cost))throw new StudyException("Maintenance obligation mismatch.");
            }
        }
        var forecasts=ConditionMaintenance.Verify(original,derived);
        if(derived.Count!=0)throw new StudyException("Unexpected maintenance obligation.");
        return forecasts;
    }
    private static int Compare(long[] a,long[] b){for(int i=0;i<a.Length;i++){int c=a[i].CompareTo(b[i]);if(c!=0)return c;}return 0;}
    // Direct source semantics, including setup interval (nonanticipatory and
    // immediately before production), same assigned worker for setup and run.
    internal static long[]? Evaluate(ScheduleSource m,Placement[] p)
    {
        if(p.Length!=m.Jobs.Length||p.Any(x=>x is null)||p.Select(x=>x.Job).Distinct().Count()!=p.Length)return null;
        var rows=new List<(Job J,Placement P,Alternative A,Worker W,int End)>();
        foreach(var x in p)
        {
            var j=m.Jobs.FirstOrDefault(j=>j.Id==x.Job);var w=m.Workers.FirstOrDefault(w=>w.Id==x.Worker);
            var a=j?.Alternatives.FirstOrDefault(a=>a.Machine==x.Machine);
            if(j is null||w is null||a is null||!w.Skills.Contains(j.Skill)||x.Start<j.Release||x.Start>j.Deadline-a.Seconds||x.Start%m.TickSeconds!=0)return null;
            rows.Add((j,x,a,w,x.Start+a.Seconds));
        }
        foreach(var r in rows)foreach(var predecessor in r.J.Predecessors)
            if(rows.Single(x=>x.J.Id==predecessor).End>r.P.Start)return null;
        long tardiness=0,setup=0,cash=0,emissions=0,quality=0;
        var reserved=new List<(string Worker,int Start,int End)>();
        foreach(var machine in m.Machines)
        {
            int end=0;string family=machine.InitialFamily;
            foreach(var r in rows.Where(r=>r.P.Machine==machine.Id).OrderBy(r=>r.P.Start))
            {
                int length=0;long cost=0;
                if(family!=r.J.Family)
                {
                    var rule=m.Setups.SingleOrDefault(t=>t.Machine==machine.Id&&t.From==family&&t.To==r.J.Family);
                    if(rule is null)return null;length=rule.Seconds;cost=rule.Cost;
                }
                int start=r.P.Start-length;
                if(start<end||start<r.J.Release||!machine.Available.Any(w=>w.Start<=start&&w.End>=r.End)||
                    !r.W.Available.Any(w=>w.Start<=start&&w.End>=r.End))return null;
                // Precedence also holds before nonanticipatory setup.
                if(r.J.Predecessors.Any(id=>rows.Single(x=>x.J.Id==id).End>start))return null;
                reserved.Add((r.W.Id,start,r.End));end=r.End;family=r.J.Family;
                tardiness+=((long)r.J.Weight)*Math.Max(0,end-r.J.Due);setup+=length;cash+=cost+r.A.Cost;emissions+=r.A.Emissions;quality+=r.A.QualityLoss;
            }
        }
        foreach(var group in reserved.GroupBy(x=>x.Worker))
        {int end=0;foreach(var r in group.OrderBy(x=>x.Start)){if(r.Start<end)return null;end=r.End;}}
        return m.Objectives.Select(o=>o switch{"tardiness"=>tardiness,"setupSeconds"=>setup,"cash"=>cash,"emissions"=>emissions,"qualityLoss"=>quality,_=>throw new StudyException("objective")}).ToArray();
    }
}
