using System.Diagnostics;
using Google.OrTools.Sat;
using WowDi.Research.Families;

/// <summary>CP-SAT deadline behaviour (phase 5, known issue): (1) in-process overrun of max_time_in_seconds,
/// split into model build and solve; (2) progressive incumbent journal (atomic rename) in a child process that is
/// hard-killed with its whole process tree at limit+grace, followed by exact re-verification of the recovered
/// incumbent and an orphan check.</summary>
static class CpSatLimits
{
    /// <summary>Flow-shop permutation model with a journal callback writing every improving permutation.</summary>
    public static (double BuildSeconds,double SolveSeconds,string Status,long? Makespan,int Solutions) Run(FlowShop f,double limit,int workers,string? journal)
    {
        var sw=Stopwatch.StartNew();int n=f.Jobs,m=f.Machines;long horizon=0;for(int i=0;i<m;i++)for(int j=0;j<n;j++)horizon+=f.P[i][j];
        var model=new CpModel();var s=new IntVar[m,n];
        for(int i=0;i<m;i++)for(int j=0;j<n;j++)s[i,j]=model.NewIntVar(0,horizon,"");
        for(int j=0;j<n;j++)for(int i=1;i<m;i++)model.Add(s[i,j]>=s[i-1,j]+f.P[i-1][j]);
        for(int a=0;a<n;a++)for(int b=a+1;b<n;b++){var o=model.NewBoolVar("");for(int i=0;i<m;i++){model.Add(s[i,b]>=s[i,a]+f.P[i][a]).OnlyEnforceIf(o);model.Add(s[i,a]>=s[i,b]+f.P[i][b]).OnlyEnforceIf(o.Not());}}
        var cmax=model.NewIntVar(0,horizon,"");for(int j=0;j<n;j++)model.Add(cmax>=s[m-1,j]+f.P[m-1][j]);model.Minimize(cmax);
        var build=sw.Elapsed.TotalSeconds;sw.Restart();
        var solver=new CpSolver{StringParameters=$"max_time_in_seconds:{limit.ToString(System.Globalization.CultureInfo.InvariantCulture)} num_workers:{workers} random_seed:1"};
        var cb=new Journal(s,n,cmax,journal);
        var st=solver.Solve(model,cb);
        return (build,sw.Elapsed.TotalSeconds,st.ToString(),st is CpSolverStatus.Optimal or CpSolverStatus.Feasible?solver.Value(cmax):null,cb.Count);
    }

    private sealed class Journal(IntVar[,] s,int n,IntVar cmax,string? path):CpSolverSolutionCallback
    {
        public int Count;
        public override void OnSolutionCallback()
        {
            Count++;if(path is null)return;
            var perm=Enumerable.Range(0,n).OrderBy(j=>Value(s[0,j])).ThenBy(j=>j);
            var tmp=path+".tmp";
            File.WriteAllText(tmp,$"{Value(cmax)}\n{string.Join(' ',perm)}\n");
            File.Move(tmp,path,true);   // atomic replace: a reader never sees a torn incumbent
        }
    }

    /// <summary>Parent side: start the child, kill its tree at limit+grace, then verify the journal.</summary>
    public static object Kill(FlowShop f,string name,double limit,double grace,int workers,string dll)
    {
        var dir=Path.Combine(Path.GetTempPath(),"wowdi-cpsat-"+Guid.NewGuid().ToString("N")[..8]);Directory.CreateDirectory(dir);
        var journal=Path.Combine(dir,"incumbent.txt");
        // the child is told a much larger limit than the parent enforces: it would overrun, the parent must stop it
        var psi=new ProcessStartInfo(Environment.ProcessPath!,$"{dll} cpsat-child {name} {limit*20} {workers} {journal}"){RedirectStandardOutput=true,RedirectStandardError=true};
        var sw=Stopwatch.StartNew();using var p=Process.Start(psi)!;
        bool exited=p.WaitForExit(TimeSpan.FromSeconds(limit+grace));
        int pid=p.Id;if(!exited)p.Kill(entireProcessTree:true);p.WaitForExit();
        var stopped=sw.Elapsed.TotalSeconds;
        Thread.Sleep(200);
        var orphans=Process.GetProcesses().Count(q=>{try{return q.Id==pid&&!q.HasExited;}catch{return false;}});
        object? recovered=null;
        if(File.Exists(journal))
        {
            var lines=File.ReadAllLines(journal);var claimed=long.Parse(lines[0],System.Globalization.CultureInfo.InvariantCulture);
            var perm=lines[1].Split(' ').Select(x=>int.Parse(x,System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            var v=FlowShopVerifier.Check(f,perm);
            recovered=new{claimed,verifiedMakespan=v.Makespan,valid=v.Valid&&v.Makespan<=claimed,v.Detail};
        }
        var leftoverTmp=Directory.GetFiles(dir,"*.tmp").Length;
        Directory.Delete(dir,true);
        return new{name,limit,grace,workers,killed=!exited,stoppedAfterSeconds=stopped,overrunSeconds=stopped-limit,orphans,leftoverTmp,recovered};
    }
}
