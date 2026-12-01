using Google.OrTools.Sat;

namespace WowDi.Research.Families;

/// <summary>Exact CP-SAT model of the SAME problem (permutation flow shop): one order literal per job pair shared by all
/// machines, so the feasible set equals the permutation schedules (a plain per-machine NoOverlap model would be the
/// non-permutation relaxation and is not engine-equivalent). Optional hint = a heuristic permutation (hybrid warm start).
/// The returned permutation is re-checked by FlowShopVerifier; CP-SAT's bound is reported as an engine claim only.</summary>
public static class FlowShopCpSat
{
    public sealed record Result(string Status,int[]? Permutation,long? Makespan,long? EngineBound,double Seconds,double? SecondsToFirst,int Workers);

    public static Result Solve(FlowShop f,double seconds,int workers,int[]? hint=null,int seed=1)
    {
        var sw=System.Diagnostics.Stopwatch.StartNew();
        int n=f.Jobs,m=f.Machines;long horizon=0;for(int i=0;i<m;i++)for(int j=0;j<n;j++)horizon+=f.P[i][j];
        var model=new CpModel();
        var s=new IntVar[m,n];
        for(int i=0;i<m;i++)for(int j=0;j<n;j++)s[i,j]=model.NewIntVar(0,horizon,$"s{i}_{j}");
        for(int j=0;j<n;j++)for(int i=1;i<m;i++)model.Add(s[i,j]>=s[i-1,j]+f.P[i-1][j]);
        for(int a=0;a<n;a++)for(int b=a+1;b<n;b++)
        {
            var before=model.NewBoolVar($"o{a}_{b}");
            for(int i=0;i<m;i++)
            {
                model.Add(s[i,b]>=s[i,a]+f.P[i][a]).OnlyEnforceIf(before);
                model.Add(s[i,a]>=s[i,b]+f.P[i][b]).OnlyEnforceIf(before.Not());
            }
            if(hint is not null){int pa=Array.IndexOf(hint,a),pb=Array.IndexOf(hint,b);model.AddHint(before,pa<pb);}
        }
        var cmax=model.NewIntVar(0,horizon,"cmax");
        for(int j=0;j<n;j++)model.Add(cmax>=s[m-1,j]+f.P[m-1][j]);
        model.Add(cmax>=FlowShopVerifier.LowerBound(f));   // valid redundant bound
        model.Minimize(cmax);
        if(hint is not null)
        {   // hint start times of the hinted permutation (semi-active schedule)
            var c=new long[m];
            foreach(var j in hint){long t=0;for(int i=0;i<m;i++){var st=Math.Max(c[i],t);model.AddHint(s[i,j],st);c[i]=st+f.P[i][j];t=c[i];}}
        }
        // wall budget includes model construction: CP-SAT only gets what is left (equal-budget comparisons)
        var left=Math.Max(0.05,seconds-sw.Elapsed.TotalSeconds);
        var solver=new CpSolver{StringParameters=$"max_time_in_seconds:{left.ToString(System.Globalization.CultureInfo.InvariantCulture)} num_workers:{workers} random_seed:{seed} log_search_progress:false"};
        double? first=null;var cb=new FirstSolution(()=>first??=sw.Elapsed.TotalSeconds);
        var st2=solver.Solve(model,cb);
        int[]? perm=null;long? mk=null;
        if(st2 is CpSolverStatus.Optimal or CpSolverStatus.Feasible)
        {
            perm=Enumerable.Range(0,n).OrderBy(j=>solver.Value(s[0,j])).ThenBy(j=>j).ToArray();mk=solver.Value(cmax);
        }
        return new(st2.ToString(),perm,mk,st2 is CpSolverStatus.Optimal or CpSolverStatus.Feasible?(long)Math.Ceiling(solver.BestObjectiveBound-1e-9):null,sw.Elapsed.TotalSeconds,first,workers);
    }

    private sealed class FirstSolution(Action a):CpSolverSolutionCallback{public override void OnSolutionCallback()=>a();}
}
