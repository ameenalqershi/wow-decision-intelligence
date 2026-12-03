using Google.OrTools.Sat;

namespace WowDi.Research.Families;

/// <summary>Shift rostering: E employees, D days, S shifts per day (0 = early ... S-1 = night). Each employee works at
/// most one shift per day and at most MaxDays days; after a night shift the next day's early shift is forbidden (rest);
/// unavailable (employee, day) pairs; coverage Need[d,s] must be met exactly or over-staffed. Cost = Σ assignment cost
/// (wage × shift premium + preference penalty) + Understaff[d,s] × penalty per missing person (soft coverage, so every
/// instance has a feasible roster and the objective prices unmet demand).</summary>
public sealed class Roster
{
    public required string Name {get;init;}
    public required int E {get;init;}
    public required int D {get;init;}
    public required int S {get;init;}
    public required int[,] Need {get;init;}
    public required long[,,] Cost {get;init;}      // [e,d,s]
    public required bool[,] Unavailable {get;init;} // [e,d]
    public required int MaxDays {get;init;}
    public required long ShortagePenalty {get;init;}

    public static Roster Generate(string name,int employees,int days,int seed)
    {
        var r=new Random(seed);const int S=3;
        var need=new int[days,S];for(int d=0;d<days;d++)for(int s=0;s<S;s++)need[d,s]=Math.Max(1,employees/6+r.Next(-1,3)-(d%7>=5?1:0));
        var cost=new long[employees,days,S];var un=new bool[employees,days];
        for(int e=0;e<employees;e++)
        {
            long wage=r.Next(80,140);
            for(int d=0;d<days;d++){un[e,d]=r.NextDouble()<0.08;for(int s=0;s<S;s++)cost[e,d,s]=wage*(s==2?13:10)/10+(r.NextDouble()<0.15?25:0);}
        }
        return new(){Name=name,E=employees,D=days,S=S,Need=need,Cost=cost,Unavailable=un,MaxDays=Math.Max(1,days*5/7),ShortagePenalty=1000};
    }
}

public static class RosterVerifier
{
    public sealed record Verdict(bool Valid,long Cost,int Shortage,string Detail);
    /// <summary>a[e][d] = shift index or -1 (off). Recomputes the cost; checks every rule exactly.</summary>
    public static Verdict Check(Roster r,int[][] a,long? claimed=null)
    {
        if(a.Length!=r.E||a.Any(x=>x is null||x.Length!=r.D))return new(false,0,0,"shape");
        long cost=0;var cover=new int[r.D,r.S];
        for(int e=0;e<r.E;e++)
        {
            int worked=0;
            for(int d=0;d<r.D;d++)
            {
                int s=a[e][d];if(s==-1)continue;
                if(s<0||s>=r.S)return new(false,0,0,$"employee {e} day {d}: shift {s} out of range");
                if(r.Unavailable[e,d])return new(false,0,0,$"employee {e} is unavailable on day {d}");
                if(d>0&&a[e][d-1]==r.S-1&&s==0)return new(false,0,0,$"employee {e}: early shift on day {d} right after a night shift");
                worked++;cover[d,s]++;cost+=r.Cost[e,d,s];
            }
            if(worked>r.MaxDays)return new(false,0,0,$"employee {e} works {worked} days > {r.MaxDays}");
        }
        int short_=0;for(int d=0;d<r.D;d++)for(int s=0;s<r.S;s++)short_+=Math.Max(0,r.Need[d,s]-cover[d,s]);
        cost+=short_*r.ShortagePenalty;
        if(claimed is {} c&&c!=cost)return new(false,cost,short_,$"claimed {c} but cost is {cost}");
        return new(true,cost,short_,"ok");
    }

    /// <summary>Valid lower bound: for each (day, shift) the Need cheapest available employees (or the shortage penalty if
    /// cheaper or nobody is available), ignoring one-shift-per-day, rest and day limits (a relaxation).</summary>
    public static long LowerBound(Roster r)
    {
        long lb=0;
        for(int d=0;d<r.D;d++)for(int s=0;s<r.S;s++)
        {
            var c=Enumerable.Range(0,r.E).Where(e=>!r.Unavailable[e,d]).Select(e=>Math.Min(r.Cost[e,d,s],r.ShortagePenalty)).OrderBy(x=>x).ToList();
            for(int k=0;k<r.Need[d,s];k++)lb+=k<c.Count?c[k]:r.ShortagePenalty;
        }
        return lb;
    }
}

public static class RosterSolvers
{
    public sealed record Result(string Status,int[][]? Assign,long? Cost,long? EngineBound,double Seconds);

    public static Result CpSat(Roster r,double seconds,int workers,int seed=1,Action<int[][],long>? onSolution=null)
    {
        var sw=System.Diagnostics.Stopwatch.StartNew();var m=new CpModel();
        var x=new BoolVar[r.E,r.D,r.S];var terms=new List<LinearExpr>();
        for(int e=0;e<r.E;e++)for(int d=0;d<r.D;d++)for(int s=0;s<r.S;s++){x[e,d,s]=m.NewBoolVar("");if(r.Unavailable[e,d])m.Add(x[e,d,s]==0);terms.Add(x[e,d,s]*r.Cost[e,d,s]);}
        for(int e=0;e<r.E;e++)
        {
            var days=new List<ILiteral>();
            for(int d=0;d<r.D;d++){var one=Enumerable.Range(0,r.S).Select(s=>(ILiteral)x[e,d,s]).ToArray();m.AddAtMostOne(one);foreach(var l in one)days.Add(l);}
            m.Add(LinearExpr.Sum(days.Cast<BoolVar>())<=r.MaxDays);
            for(int d=1;d<r.D;d++)m.AddBoolOr([x[e,d-1,r.S-1].Not(),x[e,d,0].Not()]);
        }
        for(int d=0;d<r.D;d++)for(int s=0;s<r.S;s++)
        {
            var sh=m.NewIntVar(0,r.Need[d,s],"");m.Add(LinearExpr.Sum(Enumerable.Range(0,r.E).Select(e=>x[e,d,s]))+sh>=r.Need[d,s]);terms.Add(sh*r.ShortagePenalty);
        }
        m.Minimize(LinearExpr.Sum(terms));
        var left=Math.Max(0.05,seconds-sw.Elapsed.TotalSeconds);
        var solver=new CpSolver{StringParameters=$"max_time_in_seconds:{left.ToString(System.Globalization.CultureInfo.InvariantCulture)} num_workers:{workers} random_seed:{seed}"};
        int[][] Read(Func<IntVar,long> val){var a=new int[r.E][];for(int e=0;e<r.E;e++){a[e]=new int[r.D];for(int d=0;d<r.D;d++){a[e][d]=-1;for(int s=0;s<r.S;s++)if(val(x[e,d,s])==1)a[e][d]=s;}}return a;}
        var st=onSolution is null?solver.Solve(m):solver.Solve(m,new Incumbents(cb=>onSolution(Read(v=>cb.Value(v)),(long)cb.ObjectiveValue())));
        if(st is not (CpSolverStatus.Optimal or CpSolverStatus.Feasible))return new(st.ToString(),null,null,null,sw.Elapsed.TotalSeconds);
        var a=new int[r.E][];
        for(int e=0;e<r.E;e++){a[e]=new int[r.D];for(int d=0;d<r.D;d++){a[e][d]=-1;for(int s=0;s<r.S;s++)if(solver.Value(x[e,d,s])==1)a[e][d]=s;}}
        return new(st.ToString(),a,(long)solver.ObjectiveValue,(long)Math.Ceiling(solver.BestObjectiveBound-1e-9),sw.Elapsed.TotalSeconds);
    }

    /// <summary>Traditional greedy: day by day, shift by shift, assign the cheapest eligible employee.</summary>
    public static Result Greedy(Roster r)
    {
        var sw=System.Diagnostics.Stopwatch.StartNew();var a=Enumerable.Range(0,r.E).Select(_=>Enumerable.Repeat(-1,r.D).ToArray()).ToArray();var worked=new int[r.E];
        for(int d=0;d<r.D;d++)for(int s=r.S-1;s>=0;s--)for(int k=0;k<r.Need[d,s];k++)
        {
            int best=-1;
            for(int e=0;e<r.E;e++)
            {
                if(a[e][d]!=-1||r.Unavailable[e,d]||worked[e]>=r.MaxDays)continue;
                if(s==0&&d>0&&a[e][d-1]==r.S-1)continue;
                if(best<0||r.Cost[e,d,s]<r.Cost[best,d,s])best=e;
            }
            if(best>=0){a[best][d]=s;worked[best]++;}
        }
        var v=RosterVerifier.Check(r,a);return new("greedy",a,v.Cost,null,sw.Elapsed.TotalSeconds);
    }
}
