using Google.OrTools.Sat;

namespace WowDi.Research.Families;

/// <summary>Job shop (Jm||Cmax): job j visits machines Route[j][k] in order with durations Dur[j][k].</summary>
public sealed class JobShop
{
    public required string Name {get;init;}
    public required int Jobs {get;init;}
    public required int Machines {get;init;}
    public required int[][] Route {get;init;}
    public required int[][] Dur {get;init;}

    /// <summary>Taillard (1993) job-shop generator: durations U[1,99] row by row from the time seed; each job starts with
    /// the identity machine order and swaps position k with a position drawn U[k, m] from the machine seed.</summary>
    public static JobShop Taillard(string name,int n,int m,long timeSeed,long machineSeed)
    {
        var d=new int[n][];var r=new int[n][];
        for(int j=0;j<n;j++){d[j]=new int[m];for(int k=0;k<m;k++)d[j][k]=Unif(ref timeSeed,1,99);}
        for(int j=0;j<n;j++){r[j]=Enumerable.Range(0,m).ToArray();for(int k=0;k<m;k++){int s=Unif(ref machineSeed,k+1,m)-1;(r[j][k],r[j][s])=(r[j][s],r[j][k]);}}
        return new(){Name=name,Jobs=n,Machines=m,Route=r,Dur=d};
    }
    static int Unif(ref long seed,int low,int high)
    {
        const long mm=2147483647,a=16807,b=127773,c=2836;long k=seed/b;seed=a*(seed%b)-k*c;if(seed<0)seed+=mm;
        return low+(int)Math.Floor(seed/(double)mm*(high-low+1));
    }
}

/// <summary>Independent exact checks and a valid lower bound.</summary>
public static class JobShopVerifier
{
    public sealed record Verdict(bool Valid,long Makespan,string Detail);

    /// <summary>start[j][k] = start of job j's k-th operation. Checks routing precedence, machine capacity (no overlap),
    /// non-negativity, and recomputes the makespan.</summary>
    public static Verdict Check(JobShop s,long[][] start,long? claimed=null)
    {
        if(start.Length!=s.Jobs||start.Any(x=>x is null||x.Length!=s.Machines))return new(false,0,"shape");
        long mk=0;var onMachine=Enumerable.Range(0,s.Machines).Select(_=>new List<(long S,long E,int J)>()).ToArray();
        for(int j=0;j<s.Jobs;j++)for(int k=0;k<s.Machines;k++)
        {
            var st=start[j][k];if(st<0)return new(false,0,$"job {j} op {k} starts before 0");
            if(k>0&&st<start[j][k-1]+s.Dur[j][k-1])return new(false,0,$"job {j} op {k} starts before its predecessor ends");
            onMachine[s.Route[j][k]].Add((st,st+s.Dur[j][k],j));mk=Math.Max(mk,st+s.Dur[j][k]);
        }
        foreach(var l in onMachine){var o=l.OrderBy(x=>x.S).ToList();for(int i=1;i<o.Count;i++)if(o[i].S<o[i-1].E)return new(false,0,$"jobs {o[i-1].J} and {o[i].J} overlap on a machine");}
        if(claimed is {} c&&c!=mk)return new(false,mk,$"claimed {c} but makespan is {mk}");
        return new(true,mk,"ok");
    }

    /// <summary>max(job lengths, one-machine relaxations): for each machine, the operations with release = work before
    /// them in their job (head) and delivery = work after (tail); the preemptive one-machine problem (Jackson's rule,
    /// largest tail first among released jobs) is solved exactly and is a valid bound (Carlier 1982).</summary>
    public static long LowerBound(JobShop s)
    {
        long lb=0;
        for(int j=0;j<s.Jobs;j++)lb=Math.Max(lb,s.Dur[j].Sum(x=>(long)x));
        for(int mch=0;mch<s.Machines;mch++)
        {
            var ops=new List<(long R,long P,long Q)>();
            for(int j=0;j<s.Jobs;j++)
            {
                int k=Array.IndexOf(s.Route[j],mch);if(k<0)continue;
                long head=0;for(int i=0;i<k;i++)head+=s.Dur[j][i];long tail=0;for(int i=k+1;i<s.Machines;i++)tail+=s.Dur[j][i];
                ops.Add((head,s.Dur[j][k],tail));
            }
            lb=Math.Max(lb,PreemptiveJackson(ops));
        }
        return lb;
    }

    static long PreemptiveJackson(List<(long R,long P,long Q)> ops)
    {
        var rem=ops.Select(o=>o.P).ToArray();var order=Enumerable.Range(0,ops.Count).OrderBy(i=>ops[i].R).ToArray();
        var ready=new PriorityQueue<int,long>();long t=0,best=0;int next=0,done=0;
        while(done<ops.Count)
        {
            if(ready.Count==0){t=Math.Max(t,ops[order[next]].R);}
            while(next<order.Length&&ops[order[next]].R<=t){ready.Enqueue(order[next],-ops[order[next]].Q);next++;}
            var i=ready.Dequeue();
            long until=next<order.Length?Math.Min(t+rem[i],ops[order[next]].R):t+rem[i];
            rem[i]-=until-t;t=until;
            if(rem[i]==0){best=Math.Max(best,t+ops[i].Q);done++;}else ready.Enqueue(i,-ops[i].Q);
        }
        return best;
    }
}

/// <summary>CP-SAT solution callback: hands every improving incumbent to the caller (used for progressive journaling so
/// that a killed or crashed solver process loses at most the work since its last incumbent).</summary>
public sealed class Incumbents(Action<CpSolverSolutionCallback> onSolution):CpSolverSolutionCallback
{
    public override void OnSolutionCallback()=>onSolution(this);
}

public static class JobShopSolvers
{
    public sealed record Result(string Status,long[][]? Start,long? Makespan,long? EngineBound,double Seconds);

    /// <summary>CP-SAT interval model (the standard formulation). Its bound is recorded as an engine claim only.</summary>
    public static Result CpSat(JobShop s,double seconds,int workers,int seed=1,Action<long[][],long>? onSolution=null)
    {
        var sw=System.Diagnostics.Stopwatch.StartNew();
        long horizon=s.Dur.Sum(r=>r.Sum(x=>(long)x));var model=new CpModel();
        var st=new IntVar[s.Jobs][];var perMachine=Enumerable.Range(0,s.Machines).Select(_=>new List<IntervalVar>()).ToArray();
        var ends=new List<IntVar>();
        for(int j=0;j<s.Jobs;j++)
        {
            st[j]=new IntVar[s.Machines];
            for(int k=0;k<s.Machines;k++)
            {
                st[j][k]=model.NewIntVar(0,horizon,"");var en=model.NewIntVar(0,horizon,"");
                perMachine[s.Route[j][k]].Add(model.NewIntervalVar(st[j][k],s.Dur[j][k],en,""));
                if(k>0)model.Add(st[j][k]>=st[j][k-1]+s.Dur[j][k-1]);
                if(k==s.Machines-1)ends.Add(en);
            }
        }
        foreach(var l in perMachine)model.AddNoOverlap(l);
        var mk=model.NewIntVar(0,horizon,"");model.AddMaxEquality(mk,ends);model.Minimize(mk);
        var left=Math.Max(0.05,seconds-sw.Elapsed.TotalSeconds);   // wall budget includes model construction
        var solver=new CpSolver{StringParameters=$"max_time_in_seconds:{left.ToString(System.Globalization.CultureInfo.InvariantCulture)} num_workers:{workers} random_seed:{seed}"};
        var status=onSolution is null?solver.Solve(model):solver.Solve(model,new Incumbents(cb=>onSolution(st.Select(r=>r.Select(v=>cb.Value(v)).ToArray()).ToArray(),cb.Value(mk))));
        if(status is not (CpSolverStatus.Optimal or CpSolverStatus.Feasible))return new(status.ToString(),null,null,null,sw.Elapsed.TotalSeconds);
        var start=st.Select(r=>r.Select(v=>solver.Value(v)).ToArray()).ToArray();
        return new(status.ToString(),start,solver.Value(mk),(long)Math.Ceiling(solver.BestObjectiveBound-1e-9),sw.Elapsed.TotalSeconds);
    }

    /// <summary>Classic dispatching rule (most work remaining first, Giffler-Thompson active schedule): fast baseline.</summary>
    public static Result Dispatch(JobShop s)
    {
        var sw=System.Diagnostics.Stopwatch.StartNew();
        var next=new int[s.Jobs];var jobReady=new long[s.Jobs];var macReady=new long[s.Machines];var start=s.Dur.Select(r=>new long[r.Length]).ToArray();
        var remaining=s.Dur.Select(r=>(long)r.Sum()).ToArray();int left=s.Jobs*s.Machines;
        while(left>0)
        {
            // earliest completion among schedulable operations defines the conflict machine (Giffler-Thompson)
            long bestEnd=long.MaxValue;int mStar=-1;
            for(int j=0;j<s.Jobs;j++)if(next[j]<s.Machines){var m=s.Route[j][next[j]];var e=Math.Max(jobReady[j],macReady[m])+s.Dur[j][next[j]];if(e<bestEnd){bestEnd=e;mStar=m;}}
            int pick=-1;long pickWork=-1;
            for(int j=0;j<s.Jobs;j++)if(next[j]<s.Machines&&s.Route[j][next[j]]==mStar&&Math.Max(jobReady[j],macReady[mStar])<bestEnd&&remaining[j]>pickWork){pick=j;pickWork=remaining[j];}
            var k=next[pick];var t0=Math.Max(jobReady[pick],macReady[mStar]);start[pick][k]=t0;
            jobReady[pick]=macReady[mStar]=t0+s.Dur[pick][k];remaining[pick]-=s.Dur[pick][k];next[pick]++;left--;
        }
        return new("rule",start,jobReady.Max(),null,sw.Elapsed.TotalSeconds);
    }
}
