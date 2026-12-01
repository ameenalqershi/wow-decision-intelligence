using WowDi.IndustrialPlanning;
using WowDi.Research.Sparse;
namespace WowDi.PreciseScheduling;

// A declared deterministic upper trend envelope, not a calibrated probability of failure.
// Offsets are seconds relative to the original UTC schedule origin, readings all in one unit.
public sealed record SensorReading(int OffsetSeconds,Q Value);
public sealed record ConditionPolicy(string Id,string Machine,string Family,string Skill,string Metric,string Unit,Q Threshold,
    SensorReading[] Readings,int MaximumAgeSeconds,int MaximumGapSeconds,int ForecastSeconds,int DurationSeconds,int LeadSeconds,
    string ReadingSource,string PolicySource,long Cost=0);
public sealed record ConditionForecast(string Policy,string Metric,string Unit,Q LastValue,Q RatePerSecond,Q? ThresholdOffsetSeconds,
    int? MaintenanceDeadlineSeconds,string Status);
internal static class ConditionMaintenance
{
    internal static void Expand(ScheduleSource m,List<Job> jobs)
    {
        var ids=new HashSet<string>(StringComparer.Ordinal);
        foreach(var p in m.ConditionPolicies??[])
        {
            Validate(m,p);
            if(!ids.Add(p.Id))throw new StudyException("Duplicate condition policy.");
            var last=p.Readings[^1];Q slope=0;
            for(int i=1;i<p.Readings.Length;i++)
                slope=Q.Max(slope,(p.Readings[i].Value-p.Readings[i-1].Value)/(p.Readings[i].OffsetSeconds-p.Readings[i-1].OffsetSeconds));
            Q? crossing=last.Value>=p.Threshold?last.OffsetSeconds:slope>0?last.OffsetSeconds+(p.Threshold-last.Value)/slope:null;
            if(crossing is not {} x||x>m.HorizonSeconds)continue;
            if(jobs.Count>=12)throw new NotSupportedException("Condition maintenance expansion exceeds 12 jobs.");
            int due=x<=0?0:checked((int)(x/m.TickSeconds).Floor()*m.TickSeconds);
            jobs.Add(new("condition:"+p.Id,p.Family,p.Skill,Math.Max(0,due-p.LeadSeconds),due,due,
                [new(p.Machine,p.DurationSeconds,p.Cost)],[],0,"maintenance"));
        }
    }
    private static void Validate(ScheduleSource m,ConditionPolicy? p)
    {
        static bool Text(string? s,int n)=>s is {Length:>0}&&s.Length<=n&&s.Trim()==s&&!s.Any(char.IsControl);
        if(p is null||!Text(p.Id,100)||!Text(p.Machine,160)||!Text(p.Family,160)||!Text(p.Skill,160)||
            !Text(p.Metric,160)||!Text(p.Unit,160)||!Text(p.ReadingSource,512)||!Text(p.PolicySource,512)||
            m.Machines is null||!m.Machines.Any(a=>a is not null&&a.Id==p.Machine)||p.Threshold<=0||
            p.Readings is not {Length:>=3 and <=128}||p.MaximumAgeSeconds<0||p.MaximumGapSeconds<=0||p.ForecastSeconds<=0||
            p.DurationSeconds<=0||p.DurationSeconds>m.HorizonSeconds||p.LeadSeconds<p.DurationSeconds||
            p.DurationSeconds%m.TickSeconds!=0||p.LeadSeconds%m.TickSeconds!=0||p.Cost is <0 or >1000000000)
            throw new StudyException("Invalid documented condition policy.");
        int previous=0;
        for(int i=0;i<p.Readings.Length;i++)
        {
            var r=p.Readings[i];
            if(r is null||r.OffsetSeconds>0||r.OffsetSeconds< -31536000||r.Value<0||
                i>0&&(r.OffsetSeconds<=previous||(long)r.OffsetSeconds-previous>p.MaximumGapSeconds))
                throw new StudyException("Invalid condition reading chronology, value or sampling gap.");
            previous=r.OffsetSeconds;
        }
        if(-(long)previous>p.MaximumAgeSeconds||(long)m.HorizonSeconds-previous>p.ForecastSeconds)
            throw new NotSupportedException("Condition readings stale or forecast horizon unsupported; provide fresh readings or approved forecast horizon.");
    }

    // Independent replay uses pairwise rate inequalities instead of the producer's
    // running maximum. It checks the generated obligation and the exact floor of
    // the crossing time before any schedule optimality is accepted.
    internal static ConditionForecast[] Verify(ScheduleSource original,Dictionary<string,Job> derived)
    {
        var forecasts=new List<ConditionForecast>();
        foreach(var p in original.ConditionPolicies??[])
        {
            var last=p.Readings[^1];
            var intervals=p.Readings.Zip(p.Readings.Skip(1),(a,b)=>(Rise:b.Value-a.Value,Dt:b.OffsetSeconds-a.OffsetSeconds)).ToArray();
            Q rate=0;
            foreach(var e in intervals)
            {
                if(e.Rise<=0)continue;
                Q candidate=e.Rise/e.Dt;
                if(intervals.All(v=>v.Rise<=candidate*v.Dt)){rate=candidate;break;}
            }
            Q? t=last.Value>=p.Threshold?last.OffsetSeconds:rate==0?null:last.OffsetSeconds+(p.Threshold-last.Value)/rate;
            int? due=null;
            if(t is {} crossing&&crossing<=original.HorizonSeconds)
            {
                int tick=original.TickSeconds;
                int floor=0;
                if(crossing>0)
                {
                    // Integer search for the last admitted grid time not exceeding crossing.
                    int lo=0,hi=original.HorizonSeconds/tick;
                    while(lo<hi){int mid=lo+(hi-lo+1)/2;if((Q)(mid*tick)<=crossing)lo=mid;else hi=mid-1;}
                    floor=lo*tick;
                }
                due=floor;
                if(!derived.Remove("condition:"+p.Id,out var j)||j.Kind!="maintenance"||j.Family!=p.Family||j.Skill!=p.Skill||
                    j.Release!=Math.Max(0,floor-p.LeadSeconds)||j.Due!=floor||j.Deadline!=floor||j.Weight!=0||j.Predecessors.Length!=0||
                    j.Alternatives.Length!=1||j.Alternatives[0]!=new Alternative(p.Machine,p.DurationSeconds,p.Cost))
                    throw new StudyException("Condition maintenance obligation mismatch.");
            }
            forecasts.Add(new(p.Id,p.Metric,p.Unit,last.Value,rate,t,due,due is null?"NoCrossingWithinDeclaredHorizon":
                due==0?"Overdue":"MaintenanceRequired"));
        }
        return forecasts.ToArray();
    }
}
