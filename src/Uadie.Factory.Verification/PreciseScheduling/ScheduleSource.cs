using WowDi.IndustrialPlanning;

namespace WowDi.PreciseScheduling;

public sealed record Window(int Start,int End);
public sealed record Machine(string Id,string InitialFamily,Window[] Available);
public sealed record Worker(string Id,string[] Skills,Window[] Available);
public sealed record Setup(string Machine,string From,string To,int Seconds,long Cost=0);
public sealed record Alternative(string Machine,int Seconds,long Cost=0,long Emissions=0,long QualityLoss=0);
public sealed record Job(string Id,string Family,string Skill,int Release,int Due,int Deadline,Alternative[] Alternatives,
    string[] Predecessors,int Weight=1,string Kind="production");
public sealed record MaintenancePolicy(string Id,string Machine,string Family,string Skill,int FirstDue,int IntervalSeconds,int DurationSeconds,int LeadSeconds,string Source,long Cost=0);
public sealed record ScheduleSource(string Schema,string TenantId,string ModelId,string RevisionId,DateTimeOffset Origin,
    int HorizonSeconds,int TickSeconds,string Currency,Machine[] Machines,Worker[] Workers,Setup[] Setups,Job[] Jobs,string[] Objectives,MaintenancePolicy[]? MaintenancePolicies=null,ConditionPolicy[]? ConditionPolicies=null,bool? Decompose=null,ErpOrigin? ErpOrigin=null);
public sealed record Placement(string Job,string Machine,string Worker,int Start);
public sealed record ScheduleProof(string Schema,string SourceSha256,string TenantId,string ModelId,string RevisionId,
    string Status,Placement[] Placements,long[]? Objective=null);
public sealed record ScheduleVerdict(string Status,string[] Objectives,long[]? Objective,long[]? Bound,long CheckedAssignments,ConditionForecast[]? ConditionForecasts=null,int? ComponentCount=null);
public sealed record ScheduleRun(string Status,ScheduleProof? Evidence,ScheduleVerdict? Verdict,long CandidateLeaves,string? Reason=null,int? ReusedComponents=null,int? SolvedComponents=null,long? BaselineCheckedAssignments=null);

public sealed class AdmittedSchedule
{
    public const long MaxAssignments=250000;
    public const int MaxSourceBytes=1024*1024;
    private readonly byte[] sourceBytes;
    public ScheduleSource Original=>StudyWire.Decode<ScheduleSource>(sourceBytes);
    public ScheduleSource Source=>Expand(Original);
    public string Hash{get;}
    private AdmittedSchedule(byte[] raw){sourceBytes=raw;Hash=StudyWire.Hash(raw);}
    private static ScheduleSource Expand(ScheduleSource m)
    {
        if(m.MaintenancePolicies is not {Length:>0}&&m.ConditionPolicies is not {Length:>0})return m;
        var policies=m.MaintenancePolicies??[];
        if(m.TickSeconds<=0||m.HorizonSeconds is <1 or >86400||m.Jobs is null||policies.Length+(m.ConditionPolicies?.Length??0)>12)throw new StudyException("Invalid maintenance scope.");
        var jobs=m.Jobs.ToList();var ids=new HashSet<string>(StringComparer.Ordinal);
        foreach(var p in policies)
        {
            if(p is null||string.IsNullOrWhiteSpace(p.Id)||p.Id.Length>100||p.Id.Trim()!=p.Id||p.Id.Any(char.IsControl)||!ids.Add(p.Id)||
                string.IsNullOrWhiteSpace(p.Source)||p.Source.Length>512||p.Source.Any(char.IsControl)||
                p.FirstDue<=0||p.IntervalSeconds<=0||p.DurationSeconds<=0||p.LeadSeconds<p.DurationSeconds||p.LeadSeconds>p.IntervalSeconds||
                p.FirstDue%m.TickSeconds!=0||p.IntervalSeconds%m.TickSeconds!=0||p.DurationSeconds%m.TickSeconds!=0||p.LeadSeconds%m.TickSeconds!=0||
                p.Cost is <0 or >1000000000||m.Machines is null||!m.Machines.Any(x=>x is not null&&x.Id==p.Machine))throw new StudyException("Invalid documented maintenance policy.");
            for(long due=p.FirstDue;due<=m.HorizonSeconds;due+=p.IntervalSeconds)
            {
                if(jobs.Count>=12)throw new NotSupportedException("Maintenance expansion exceeds 12 jobs.");
                int t=(int)due;string id="maintenance:"+p.Id+":"+t.ToString(System.Globalization.CultureInfo.InvariantCulture);
                jobs.Add(new(id,p.Family,p.Skill,Math.Max(0,t-p.LeadSeconds),t,t,[new(p.Machine,p.DurationSeconds,p.Cost)],[],0,"maintenance"));
            }
        }
        ConditionMaintenance.Expand(m,jobs);
        return m with{Jobs=jobs.ToArray()};
    }
    public static AdmittedSchedule Read(byte[] raw)
    {
        if(raw.Length is <1 or >MaxSourceBytes)throw new StudyException("Schedule source size.");
        raw=raw.ToArray();var m=Expand(StudyWire.Decode<ScheduleSource>(raw));
        void Need(bool ok,string field){if(!ok)throw new StudyException("Invalid schedule "+field+".");}
        void Id(string? id)=>Need(id is {Length:>0 and <=160}&&id.Trim()==id&&!id.Any(char.IsControl),"identifier");
        Id(m.TenantId);Id(m.ModelId);Id(m.RevisionId);
        Need(m.Schema=="wowdi.precise-scheduling/1"&&m.Origin.Offset==TimeSpan.Zero&&m.Origin<=DateTimeOffset.MaxValue.AddDays(-1)
            &&m.HorizonSeconds is >=1 and <=86400&&m.TickSeconds is >=1 and <=3600&&m.HorizonSeconds%m.TickSeconds==0,"clock");
        Need(m.Currency is {Length:3}&&m.Currency.All(c=>c is >= 'A' and <= 'Z'),"currency");
        if (m.ErpOrigin is {} origin)
        {
            Need(origin.UnitConversions is null, "ERP schedule units");
            Admission.ValidateErpOrigin(origin, m.Currency, "wowdi.schedule-erp/import-1");
        }
        bool Tick(int t)=>t>=0&&t<=m.HorizonSeconds&&t%m.TickSeconds==0;
        void Windows(Window[]? windows)
        {
            Need(windows is {Length:>0 and <=128},"calendar");
            int end=-1;
            foreach(var w in windows!.OrderBy(w=>w?.Start))
            {Need(w is not null&&Tick(w.Start)&&Tick(w.End)&&w.Start<w.End&&w.Start>=end,"calendar interval");end=w!.End;}
        }
        int jobLimit=m.Decompose==true?128:12,machineLimit=m.Decompose==true?128:16,workerLimit=m.Decompose==true?128:32;
        Need(m.Machines is {Length:>0}&&m.Machines.Length<=machineLimit&&m.Workers is {Length:>0}&&m.Workers.Length<=workerLimit&&m.Jobs is {Length:>0}&&m.Jobs.Length<=jobLimit
            &&m.Setups is {Length:<=4096}&&m.Objectives is {Length:>0 and <=5},"dimensions");
        var machines=new HashSet<string>(StringComparer.Ordinal);var workers=new HashSet<string>(StringComparer.Ordinal);
        var jobs=new HashSet<string>(StringComparer.Ordinal);var families=new HashSet<string>(StringComparer.Ordinal);
        foreach(var a in m.Machines){Need(a is not null,"machine");Id(a!.Id);Id(a.InitialFamily);Need(machines.Add(a.Id),"duplicate machine");families.Add(a.InitialFamily);Windows(a.Available);}
        foreach(var w in m.Workers){Need(w is not null,"worker");Id(w!.Id);Need(workers.Add(w.Id)&&w.Skills is {Length:>0 and <=128},"worker skills");foreach(var skill in w.Skills)Id(skill);Need(w.Skills.Distinct().Count()==w.Skills.Length,"duplicate skill");Windows(w.Available);}
        bool Money(long n)=>n is >=0 and <=1000000000;
        foreach(var j in m.Jobs)
        {
            Need(j is not null,"job");Id(j!.Id);Id(j.Family);Id(j.Skill);families.Add(j.Family);
            Need(jobs.Add(j.Id)&&Tick(j.Release)&&Tick(j.Due)&&Tick(j.Deadline)&&j.Release<=j.Due&&j.Due<=j.Deadline
                &&j.Weight is >=0 and <=1000000&&j.Kind is "production" or "maintenance"&&j.Alternatives is {Length:>0 and <=16}
                &&j.Predecessors is {Length:<=12},"job");
            var options=new HashSet<string>();
            foreach(var a in j.Alternatives){Need(a is not null&&machines.Contains(a.Machine)&&options.Add(a.Machine)&&Tick(a.Seconds)&&a.Seconds>0&&Money(a.Cost)&&Money(a.Emissions)&&Money(a.QualityLoss),"alternative");}
        }
        foreach(var j in m.Jobs)Need(j.Predecessors.All(p=>jobs.Contains(p)&&p!=j.Id)&&j.Predecessors.Distinct().Count()==j.Predecessors.Length,"precedence");
        var done=new HashSet<string>();while(done.Count<m.Jobs.Length){int before=done.Count;foreach(var j in m.Jobs)if(j.Predecessors.All(done.Contains))done.Add(j.Id);Need(done.Count>before,"precedence cycle");}
        var transitions=new HashSet<(string,string,string)>();
        foreach(var t in m.Setups)Need(t is not null&&machines.Contains(t.Machine)&&families.Contains(t.From)&&families.Contains(t.To)&&t.From!=t.To
            &&Tick(t.Seconds)&&Money(t.Cost)&&transitions.Add((t.Machine,t.From,t.To)),"setup");
        Need(m.Objectives.All(o=>o is "tardiness" or "setupSeconds" or "cash" or "emissions" or "qualityLoss")
            &&m.Objectives.Distinct().Count()==m.Objectives.Length,"objectives");
        // Bound the independent verifier before any search; count all raw grid assignments.
        long total=0,replayTotal=0;
        foreach(var part in ScheduleComponents.Partition(m))
        {
        if(part.Jobs.Length>12)throw new NotSupportedException("Coupled component exceeds 12 jobs.");
        long product=1;bool empty=false;
        foreach(var j in part.Jobs)
        {
            long choices=0;long eligible=part.Workers.Count(w=>w.Skills.Contains(j.Skill));
            foreach(var a in j.Alternatives)if(j.Deadline-j.Release>=a.Seconds)choices+=eligible*((j.Deadline-j.Release-a.Seconds)/m.TickSeconds+1);
            total+=choices;
            if(total>MaxAssignments)throw new NotSupportedException("Schedule choice budget exceeds 250000.");
            if(choices==0){empty=true;continue;}
            if(!empty){if(product>MaxAssignments/choices)throw new NotSupportedException("Schedule Cartesian proof budget exceeds 250000 assignments.");product*=choices;}
        }
        replayTotal+=empty?0:product;
        if(replayTotal>MaxAssignments)throw new NotSupportedException("Combined component replay budget exceeds 250000 assignments.");
        }
        return new(raw);
    }
}
