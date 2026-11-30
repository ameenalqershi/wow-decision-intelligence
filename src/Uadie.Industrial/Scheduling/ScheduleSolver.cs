using WowDi.PreciseScheduling;

namespace WowDi.IndustrialPlanning;

public static class ScheduleSolver
{
    public static ScheduleRun Solve(AdmittedSchedule admitted,CancellationToken ct=default)
    {
        return SolveCore(admitted,null,null,ct);
    }
    public static ScheduleRun Reoptimize(AdmittedSchedule baseline,ScheduleProof previous,AdmittedSchedule revised,CancellationToken ct=default)
    {
        var old=baseline.Source;var next=revised.Source;
        if(old.TenantId!=next.TenantId||old.ModelId!=next.ModelId||old.RevisionId==next.RevisionId||
            old.Decompose!=true||next.Decompose!=true)
            throw new StudyException("Incremental scheduling requires distinct revisions of the same decomposed model.");
        var verified=ScheduleVerifier.Replay(baseline,previous,ct);
        if(verified.Status!="ProvenOptimal")throw new NotSupportedException("Incremental scheduling requires an optimal baseline.");
        var cache=new Dictionary<string,(byte[] Bytes,Placement[] Placements,long[] Score)>(StringComparer.Ordinal);
        foreach(var part in ScheduleComponents.Partition(old))
        {
            ct.ThrowIfCancellationRequested();
            var bytes=ComponentBytes(part);
            var ids=part.Jobs.Select(j=>j.Id).ToHashSet(StringComparer.Ordinal);
            var placements=previous.Placements.Where(p=>ids.Contains(p.Job)).ToArray();
            var score=ScheduleVerifier.Evaluate(part,placements)??throw new StudyException("Invalid baseline component.");
            cache.Add(StudyWire.Hash(bytes),(bytes,placements,score));
        }
        return SolveCore(revised,cache,verified.CheckedAssignments,ct);
    }
    // Only revision identity is normalized. All source semantics, clock,
    // alternative resources, calendars, setup rules and objectives remain bound.
    private static byte[] ComponentBytes(ScheduleSource part)=>StudyWire.Encode(part with{RevisionId="component"});
    private static ScheduleRun SolveCore(AdmittedSchedule admitted,Dictionary<string,(byte[] Bytes,Placement[] Placements,long[] Score)>? cache,long? baselineChecked,CancellationToken ct)
    {
        int reused=0,solved=0;
        var m=admitted.Source;var placements=new List<Placement>();long[]? score=new long[m.Objectives.Length];long leaves=0;
        foreach(var part in ScheduleComponents.Partition(m))
        {
            ct.ThrowIfCancellationRequested();
            (Placement[]? Best,long[]? Score,long Leaves) local;
            var bytes=cache is null?null:ComponentBytes(part);
            if(bytes is not null&&cache!.TryGetValue(StudyWire.Hash(bytes),out var entry)&&bytes.AsSpan().SequenceEqual(entry.Bytes))
            {local=(entry.Placements,entry.Score,0);reused++;}
            else {local=SolvePart(part,ct);solved++;}
            leaves+=local.Leaves;
            if(local.Score is null){score=null;break;}
            for(int i=0;i<score!.Length;i++)score[i]=checked(score[i]+local.Score[i]);
            placements.AddRange(local.Best!);
        }
        var proof=new ScheduleProof("wowdi.precise-schedule-proof/1",admitted.Hash,m.TenantId,m.ModelId,m.RevisionId,
            score is null?"ProvenInfeasible":"ProvenOptimal",score is null?[]:placements.OrderBy(x=>x.Job,StringComparer.Ordinal).ToArray(),score);
        var verdict=ScheduleVerifier.Replay(admitted,proof,ct);
        return new(verdict.Status,proof,verdict,leaves,ReusedComponents:cache is null?null:reused,SolvedComponents:cache is null?null:solved,BaselineCheckedAssignments:baselineChecked);
    }
    private static (Placement[]? Best,long[]? Score,long Leaves) SolvePart(ScheduleSource m,CancellationToken ct)
    {
        var options=m.Jobs.Select(j=>
            (from a in j.Alternatives from w in m.Workers where w.Skills.Contains(j.Skill)
             from k in Enumerable.Range(0,Math.Max(0,(j.Deadline-j.Release-a.Seconds)/m.TickSeconds+1))
             let t=j.Release+k*m.TickSeconds
             where t+a.Seconds<=j.Deadline&&w.Available.Any(v=>v.Start<=t&&v.End>=t+a.Seconds)
                &&m.Machines.Single(z=>z.Id==a.Machine).Available.Any(v=>v.Start<=t&&v.End>=t+a.Seconds)
             select new Choice(j,a,w,t)).ToArray()).OrderBy(x=>x.Length).ToArray();
        var picked=new List<Choice>();Placement[]? best=null;long[]? score=null;long leaves=0;
        bool Overlap(int a,int b,int c,int d)=>a<d&&c<b;
        void Search(int layer)
        {
            ct.ThrowIfCancellationRequested();
            if(layer==options.Length)
            {
                leaves++;
                var spans=new List<(Choice C,int Begin)>();long cash=0,setup=0,tardy=0,emissions=0,quality=0;
                foreach(var machine in m.Machines)
                {
                    var previous=machine.InitialFamily;int free=0;
                    foreach(var c in picked.Where(c=>c.A.Machine==machine.Id).OrderBy(c=>c.Start))
                    {
                        var rule=previous==c.J.Family?null:m.Setups.FirstOrDefault(s=>s.Machine==machine.Id&&s.From==previous&&s.To==c.J.Family);
                        if(previous!=c.J.Family&&rule is null)return;
                        int begin=c.Start-(rule?.Seconds??0);
                        if(begin<free||begin<c.J.Release||!machine.Available.Any(v=>v.Start<=begin&&v.End>=c.End)||
                            !c.W.Available.Any(v=>v.Start<=begin&&v.End>=c.End)||c.J.Predecessors.Any(id=>picked.Single(x=>x.J.Id==id).End>begin)||
                            spans.Any(x=>x.C.W.Id==c.W.Id&&Overlap(x.Begin,x.C.End,begin,c.End)))return;
                        spans.Add((c,begin));free=c.End;previous=c.J.Family;
                        setup+=rule?.Seconds??0;cash+=c.A.Cost+(rule?.Cost??0);emissions+=c.A.Emissions;quality+=c.A.QualityLoss;
                        tardy+=(long)c.J.Weight*Math.Max(0,c.End-c.J.Due);
                    }
                }
                var v=m.Objectives.Select(o=>o switch{"cash"=>cash,"setupSeconds"=>setup,"emissions"=>emissions,"qualityLoss"=>quality,_=>tardy}).ToArray();
                bool better=score is null;
                if(score is not null)for(int i=0;i<v.Length;i++){if(v[i]==score[i])continue;better=v[i]<score[i];break;}
                if(better){score=v;best=picked.Select(x=>new Placement(x.J.Id,x.A.Machine,x.W.Id,x.Start)).OrderBy(x=>x.Job,StringComparer.Ordinal).ToArray();}
                return;
            }
            foreach(var c in options[layer])
            {
                if(picked.Any(x=>((x.A.Machine==c.A.Machine||x.W.Id==c.W.Id)&&Overlap(x.Start,x.End,c.Start,c.End))
                    ||c.J.Predecessors.Contains(x.J.Id)&&x.End>c.Start||x.J.Predecessors.Contains(c.J.Id)&&c.End>x.Start))continue;
                picked.Add(c);Search(layer+1);picked.RemoveAt(picked.Count-1);
            }
        }
        Search(0);
        return(best,score,leaves);
    }
    private sealed record Choice(Job J,Alternative A,Worker W,int Start){public int End=>Start+A.Seconds;}
}
