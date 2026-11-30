namespace WowDi.PreciseScheduling;

// A component includes every job that might share a machine, worker or
// precedence constraint. Calendar and setup semantics are local to resources.
// No assumption is made about the eventual assignment of alternative machines.
public static class ScheduleComponents
{
    public static ScheduleSource[] Partition(ScheduleSource m)
    {
        if(m.Decompose!=true)return [m];
        var jobs=m.Jobs;var parent=Enumerable.Range(0,jobs.Length).ToArray();
        int Root(int i){while(parent[i]!=i){parent[i]=parent[parent[i]];i=parent[i];}return i;}
        void Join(int i,int j){parent[Root(i)]=Root(j);}
        var machineOwner=new Dictionary<string,int>(StringComparer.Ordinal);
        var workerOwner=new Dictionary<string,int>(StringComparer.Ordinal);
        var index=jobs.Select((j,i)=>(j.Id,i)).ToDictionary(x=>x.Id,x=>x.i,StringComparer.Ordinal);
        for(int i=0;i<jobs.Length;i++)
        {
            var j=jobs[i];
            foreach(var a in j.Alternatives){if(machineOwner.TryGetValue(a.Machine,out int first))Join(i,first);else machineOwner.Add(a.Machine,i);}
            foreach(var w in m.Workers.Where(w=>w.Skills.Contains(j.Skill)))
            {if(workerOwner.TryGetValue(w.Id,out int first))Join(i,first);else workerOwner.Add(w.Id,i);}
            foreach(var p in j.Predecessors)Join(i,index[p]);
        }
        return Enumerable.Range(0,jobs.Length).GroupBy(Root).Select(g=>Project(m,g.Select(i=>jobs[i]).ToArray())).ToArray();
    }
    internal static ScheduleSource Project(ScheduleSource m,Job[] jobs)
    {
        var machines=jobs.SelectMany(j=>j.Alternatives).Select(a=>a.Machine).ToHashSet(StringComparer.Ordinal);
        var skills=jobs.Select(j=>j.Skill).ToHashSet(StringComparer.Ordinal);
        return m with{Jobs=jobs,Machines=m.Machines.Where(a=>machines.Contains(a.Id)).ToArray(),
            Workers=m.Workers.Where(w=>w.Skills.Any(skills.Contains)).ToArray(),
            Setups=m.Setups.Where(s=>machines.Contains(s.Machine)).ToArray(),MaintenancePolicies=null,ConditionPolicies=null,Decompose=null};
    }
    // Independent replay checks the partition, including all possible
    // resources rather than only resources used by the proposed solution.
    internal static void ValidatePartition(ScheduleSource m,ScheduleSource[] parts)
    {
        var assigned=new Dictionary<string,int>(StringComparer.Ordinal);
        var machines=new HashSet<string>(StringComparer.Ordinal);
        var workers=new HashSet<string>(StringComparer.Ordinal);
        for(int i=0;i<parts.Length;i++)
        {
            var p=parts[i];
            foreach(var j in p.Jobs)
                if(!assigned.TryAdd(j.Id,i))throw new WowDi.IndustrialPlanning.StudyException("Duplicate component job.");
            foreach(var a in p.Machines)if(!machines.Add(a.Id))throw new WowDi.IndustrialPlanning.StudyException("Shared component machine.");
            foreach(var w in p.Workers)if(!workers.Add(w.Id))throw new WowDi.IndustrialPlanning.StudyException("Shared component worker.");
            foreach(var j in p.Jobs)
                if(j.Alternatives.Any(a=>!p.Machines.Any(x=>x.Id==a.Machine))||
                    m.Workers.Any(w=>w.Skills.Contains(j.Skill)&&!p.Workers.Any(x=>x.Id==w.Id)))
                    throw new WowDi.IndustrialPlanning.StudyException("Incomplete component resources.");
        }
        if(assigned.Count!=m.Jobs.Length||m.Jobs.Any(j=>!assigned.ContainsKey(j.Id)||j.Predecessors.Any(p=>assigned[p]!=assigned[j.Id])))
            throw new WowDi.IndustrialPlanning.StudyException("Incomplete or coupled component jobs.");
    }
}
