using WowDi.Research.Families;
using Xunit;

namespace WowDi.Research.Families.Tests;

public sealed class FjspTests
{
    private static Fjsp Tiny(int seed)
    {
        var r=new Random(seed);int M=2;
        var ops=Enumerable.Range(0,3).Select(_=>Enumerable.Range(0,2).Select(_=>
            Enumerable.Range(0,M).OrderBy(_=>r.Next()).Take(1+r.Next(2)).Select(m=>new Fjsp.Alt(m,1+r.Next(6))).ToArray()).ToArray()).ToArray();
        return new Fjsp{Name="tiny"+seed,Machines=M,Ops=ops,Release=[0,r.Next(3),r.Next(3)],Family=[0,1,r.Next(2)],
            Setup=[[[0,1+r.Next(3)],[1+r.Next(3),0]],[[0,2],[1,0]]],Downtime=seed%2==0?[(r.Next(M),3,5)]:[]};
    }

    /// <summary>Exhaustive optimum: every job-order-respecting interleaving x every alternative choice, decoded by
    /// appending each operation on its machine at the earliest time (setup and downtime respected). Every semi-active
    /// schedule is produced by some (order, choice), so the minimum makespan is exact.</summary>
    private static long BruteForce(Fjsp f)
    {
        var ops=Enumerable.Range(0,f.Jobs).SelectMany(j=>Enumerable.Range(0,f.Ops[j].Length).Select(k=>(j,k))).ToList();
        long best=long.MaxValue;
        IEnumerable<List<(int J,int K)>> Orders(List<(int J,int K)> acc,int[] next)
        {
            if(acc.Count==ops.Count){yield return acc;yield break;}
            for(int j=0;j<f.Jobs;j++)if(next[j]<f.Ops[j].Length){acc.Add((j,next[j]));next[j]++;foreach(var o in Orders(acc,next))yield return o;next[j]--;acc.RemoveAt(acc.Count-1);}
        }
        var choices=ops.Select(o=>f.Ops[o.j][o.k].Length).ToArray();
        foreach(var order in Orders([],new int[f.Jobs]))
        {
            var idx=order.Select(o=>ops.IndexOf(o)).ToArray();var c=new int[ops.Count];
            while(true)
            {
                var ready=Enumerable.Range(0,f.Jobs).Select(j=>(long)f.Rel(j)).ToArray();var mEnd=new long[f.Machines];var mLast=Enumerable.Repeat(-1,f.Machines).ToArray();
                foreach(var (pos,(j,k)) in idx.Zip(order))
                {
                    var a=f.Ops[j][k][c[pos]];long t=Math.Max(ready[j],mLast[a.Machine]<0?0:mEnd[a.Machine]+f.SetupTime(a.Machine,mLast[a.Machine],j));
                    foreach(var (dm,ds,de) in f.Downtime)if(dm==a.Machine&&t<de&&ds<t+a.Duration)t=de;
                    ready[j]=t+a.Duration;mEnd[a.Machine]=t+a.Duration;mLast[a.Machine]=j;
                }
                best=Math.Min(best,ready.Max());
                int p=0;while(p<c.Length&&++c[p]==choices[p]){c[p]=0;p++;}if(p==c.Length)break;
            }
        }
        return best;
    }

    /// <summary>All (makespan, cost) outcomes of every semi-active schedule (same decoder as <see cref="BruteForce"/>).</summary>
    private static HashSet<(long Mk,long Cost)> Outcomes(Fjsp f)
    {
        var ops=Enumerable.Range(0,f.Jobs).SelectMany(j=>Enumerable.Range(0,f.Ops[j].Length).Select(k=>(j,k))).ToList();var res=new HashSet<(long,long)>();
        IEnumerable<List<(int J,int K)>> Orders(List<(int J,int K)> acc,int[] next)
        {
            if(acc.Count==ops.Count){yield return acc;yield break;}
            for(int j=0;j<f.Jobs;j++)if(next[j]<f.Ops[j].Length){acc.Add((j,next[j]));next[j]++;foreach(var o in Orders(acc,next))yield return o;next[j]--;acc.RemoveAt(acc.Count-1);}
        }
        var choices=ops.Select(o=>f.Ops[o.j][o.k].Length).ToArray();
        foreach(var order in Orders([],new int[f.Jobs]))
        {
            var idx=order.Select(o=>ops.IndexOf(o)).ToArray();var c=new int[ops.Count];
            while(true)
            {
                var ready=Enumerable.Range(0,f.Jobs).Select(j=>(long)f.Rel(j)).ToArray();var mEnd=new long[f.Machines];var mLast=Enumerable.Repeat(-1,f.Machines).ToArray();long cost=0;
                foreach(var (pos,(j,k)) in idx.Zip(order))
                {
                    var a=f.Ops[j][k][c[pos]];cost+=a.Cost;long t=Math.Max(ready[j],mLast[a.Machine]<0?0:mEnd[a.Machine]+f.SetupTime(a.Machine,mLast[a.Machine],j));
                    foreach(var (dm,ds,de) in f.Downtime)if(dm==a.Machine&&t<de&&ds<t+a.Duration)t=de;
                    ready[j]=t+a.Duration;mEnd[a.Machine]=t+a.Duration;mLast[a.Machine]=j;
                }
                res.Add((ready.Max(),cost));
                int p=0;while(p<c.Length&&++c[p]==choices[p]){c[p]=0;p++;}if(p==c.Length)break;
            }
        }
        return res;
    }

    [Fact]
    public void Pareto_front_of_makespan_and_cost_matches_exhaustive_enumeration()
    {
        for(int s=0;s<12;s++)
        {
            var t=Tiny(s);var r=new Random(s+50);
            var f=new Fjsp{Name=t.Name,Machines=t.Machines,Ops=t.Ops.Select(o=>o.Select(op=>op.Select(a=>a with{Cost=1+r.Next(9)}).ToArray()).ToArray()).ToArray(),
                Release=t.Release,Family=t.Family,Setup=t.Setup,Downtime=t.Downtime};
            var all=Outcomes(f);
            var truth=all.Where(p=>!all.Any(q=>q.Mk<=p.Mk&&q.Cost<=p.Cost&&q!=p)).OrderBy(p=>p.Mk).ToList();
            var front=FjspSolvers.Pareto(f,"makespan","cost",20,10);
            Assert.All(front,p=>Assert.True(p.Proven));
            Assert.Equal(truth.Select(p=>(p.Mk,p.Cost)),front.Select(p=>(p.A,p.B)));
            foreach(var p in front){var v=FjspVerifier.Check(f,p.S);Assert.True(v.Valid);Assert.Equal(p.A,v.Makespan);Assert.Equal(p.B,v.Cost);}
        }
    }

    [Fact]
    public void Requested_weights_and_caps_are_respected_exactly()
    {
        var f=Fjsp.Generate("w",6,3,3,9);
        var w=f.With((2,1,1));var c=FjspSolvers.CpSat(w,3,1,hint:FjspSolvers.Dispatch(f).Schedule);var v=FjspVerifier.Check(w,c.Schedule!);
        Assert.True(v.Valid);Assert.Equal(c.Objective,2*v.Makespan+v.WeightedTardiness+v.Cost);Assert.True(FjspVerifier.LowerBound(w)<=c.Objective);
        var capped=f.With((1,0,0),capC:v.Cost-1);   // a cost limit below the plan's cost: that plan must now be rejected
        Assert.False(FjspVerifier.Check(capped,c.Schedule!).Valid);
        var c2=FjspSolvers.CpSat(capped,3,1);
        if(c2.Schedule is not null){var v2=FjspVerifier.Check(capped,c2.Schedule);Assert.True(v2.Valid);Assert.True(v2.Cost<=v.Cost-1);}
    }

    [Fact]
    public void CpSat_optimum_matches_exhaustive_search_and_bound_is_valid()
    {
        for(int s=0;s<25;s++)
        {
            var f=Tiny(s);var opt=BruteForce(f);
            var c=FjspSolvers.CpSat(f,10,1);
            Assert.Equal("Optimal",c.Status);
            var v=FjspVerifier.Check(f,c.Schedule!);Assert.True(v.Valid,v.Detail);
            Assert.Equal(opt,v.Makespan);Assert.Equal(c.Objective,v.Makespan);
            Assert.True(FjspVerifier.LowerBound(f)<=opt);
            var d=FjspSolvers.Dispatch(f);Assert.True(FjspVerifier.Check(f,d.Schedule!).Valid);Assert.True(d.Objective>=opt);
        }
    }

    [Fact]
    public void NoOverlap_model_without_setups_matches_exhaustive_search()
    {
        for(int s=0;s<15;s++)
        {
            var t=Tiny(100+s);var f=new Fjsp{Name=t.Name,Machines=t.Machines,Ops=t.Ops,Release=t.Release,Downtime=t.Downtime};   // no setups
            var c=FjspSolvers.CpSat(f,10,1);Assert.Equal("Optimal",c.Status);
            var v=FjspVerifier.Check(f,c.Schedule!);Assert.True(v.Valid,v.Detail);Assert.Equal(BruteForce(f),v.Makespan);
        }
    }

    [Fact]
    public void Industrial_instances_solve_validly_with_every_side_constraint()
    {
        foreach(var wt in new[]{false,true})for(int s=0;s<6;s++)
        {
            var f=Fjsp.Generate("g"+s,8,4,3,s);f=new Fjsp{Name=f.Name,Machines=f.Machines,Ops=f.Ops,Release=f.Release,Due=f.Due,Weight=f.Weight,Family=f.Family,Setup=f.Setup,
                Downtime=f.Downtime,OperatorCapacity=f.OperatorCapacity,WeightedTardiness=wt};
            var d=FjspSolvers.Dispatch(f);var dv=FjspVerifier.Check(f,d.Schedule!);Assert.True(dv.Valid,dv.Detail);
            var c=FjspSolvers.CpSat(f,3,1,hint:d.Schedule);
            Assert.NotNull(c.Schedule);var cv=FjspVerifier.Check(f,c.Schedule!);Assert.True(cv.Valid,cv.Detail);
            Assert.Equal(c.Objective,FjspVerifier.Objective(f,cv));
            Assert.True(FjspVerifier.Objective(f,cv)<=FjspVerifier.Objective(f,dv));   // warm-started: never worse than the rule
            Assert.True(FjspVerifier.LowerBound(f)<=FjspVerifier.Objective(f,cv));
        }
    }

    [Fact]
    public void Verifier_rejects_every_violation_class()
    {
        var f=Fjsp.Generate("v",6,3,3,7);var s=FjspSolvers.Dispatch(f).Schedule!;
        Assert.True(FjspVerifier.Check(f,s).Valid);
        FjspSchedule Copy()=>new(s.Choice.Select(x=>(int[])x.Clone()).ToArray(),s.Start.Select(x=>(long[])x.Clone()).ToArray());
        string Why(FjspSchedule t){var v=FjspVerifier.Check(f,t);Assert.False(v.Valid);return v.Detail;}
        {var t=Copy();t.Choice[0][0]=f.Ops[0][0].Length;Assert.Contains("does not exist",Why(t));}
        {var t=Copy();t.Start[1]=t.Start[1][..^1];Assert.Contains("shape",Why(t));}
        {var j=Enumerable.Range(0,f.Jobs).First(j=>f.Rel(j)>0);var t=Copy();var shift=t.Start[j][0]-f.Rel(j)+1;for(int k=0;k<t.Start[j].Length;k++)t.Start[j][k]-=shift;Assert.Contains("release",Why(t));}
        {var t=Copy();t.Start[2][1]=t.Start[2][0];Assert.Contains("before op 0 ends",Why(t));}
        {   // move an operation onto another job's slot on the same machine (overlap / missing setup)
            var t=Copy();var a=f.Ops[0][0][t.Choice[0][0]];
            var other=Enumerable.Range(1,f.Jobs-1).SelectMany(j=>Enumerable.Range(0,f.Ops[j].Length).Select(k=>(j,k))).First(x=>f.Ops[x.j][x.k][t.Choice[x.j][x.k]].Machine==a.Machine);
            var delta=t.Start[other.j][other.k]-t.Start[0][0];for(int k=0;k<t.Start[0].Length;k++)t.Start[0][k]+=delta;
            Assert.Matches("machine|downtime|operators",Why(t));
        }
        {   // downtime: put an operation exactly into a downtime window of its machine
            var (dm,ds,_)=f.Downtime[0];var hit=Enumerable.Range(0,f.Jobs).SelectMany(j=>Enumerable.Range(0,f.Ops[j].Length).Select(k=>(j,k))).Where(x=>x.k==f.Ops[x.j].Length-1)
                .Select(x=>(x.j,x.k,c:Array.FindIndex(f.Ops[x.j][x.k],a=>a.Machine==dm))).FirstOrDefault(x=>x.c>=0);
            if(hit.c>=0){var t=Copy();t.Choice[hit.j][hit.k]=hit.c;t.Start[hit.j][hit.k]=Math.Max(ds,t.Start[hit.j][hit.k]);if(t.Start[hit.j][hit.k]<ds+1)t.Start[hit.j][hit.k]=ds;
                var v=FjspVerifier.Check(f,t);Assert.False(v.Valid);}
        }
        {   // operators: capacity 0 makes every operator-using schedule invalid
            var g=new Fjsp{Name="o",Machines=f.Machines,Ops=f.Ops,Release=f.Release,Due=f.Due,Weight=f.Weight,Family=f.Family,Setup=f.Setup,Downtime=f.Downtime,OperatorCapacity=0};
            if(f.Ops.Any(o=>o.Any(op=>op.Any(a=>a.Operators>0))))Assert.Contains("operators",FjspVerifier.Check(g,s).Detail);
        }
    }

    [Fact]
    public void Machine_failure_repair_keeps_the_past_and_stays_valid()
    {
        for(int s=0;s<5;s++)
        {
            var f=Fjsp.Generate("r"+s,8,4,3,100+s);var plan=FjspSolvers.CpSat(f,2,1,hint:FjspSolvers.Dispatch(f).Schedule).Schedule!;
            int mk=(int)FjspVerifier.Check(f,plan).Makespan,t=mk/3;int busiest=Enumerable.Range(0,f.Machines).OrderByDescending(m=>
                Enumerable.Range(0,f.Jobs).Sum(j=>Enumerable.Range(0,f.Ops[j].Length).Count(k=>f.Ops[j][k][plan.Choice[j][k]].Machine==m))).First();
            var (g,frozen)=FjspSolvers.Disrupt(f,plan,busiest,t,mk/4);
            var rule=FjspSolvers.Dispatch(g,frozen,t);var rv=FjspVerifier.Check(g,rule.Schedule!);Assert.True(rv.Valid,rv.Detail);
            var rep=FjspSolvers.CpSat(g,2,1,hint:rule.Schedule,fixedOps:frozen,notBefore:t);
            var v=FjspVerifier.Check(g,rep.Schedule!);Assert.True(v.Valid,v.Detail);
            foreach(var ((j,k),(c,st)) in frozen){Assert.Equal(c,rep.Schedule!.Choice[j][k]);Assert.Equal(st,rep.Schedule.Start[j][k]);}
            Assert.True(v.Makespan<=rv.Makespan);
        }
    }

    [Fact]
    public void Parses_the_brandimarte_format()
    {
        var f=Fjsp.Parse("x","2 2\n2 1 0 3 2 0 2 1 4\n1 1 1 5\n",zeroBased:true);
        Assert.Equal(2,f.Jobs);Assert.Equal(2,f.Ops[0].Length);Assert.Equal(new Fjsp.Alt(1,4),f.Ops[0][1][1]);
        Assert.Throws<FormatException>(()=>Fjsp.Parse("x","1 2\n1 1 2 3\n",zeroBased:true));   // machine 2 does not exist
        Assert.Throws<FormatException>(()=>Fjsp.Parse("x","1 2\n1 1 0 3 9\n",zeroBased:true)); // trailing data
    }
}
