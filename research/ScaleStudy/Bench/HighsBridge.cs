using System.Diagnostics;
using WowDi.Research.Sparse;

namespace ScaleBench;

/// <summary>RESEARCH harness: passes a SparseModel to HiGHS 1.16. The engine receives binary64 data (rationals rounded to
/// nearest); exactness is restored afterwards by the independent sparse verifier and the exact safe bound.</summary>
public static class HighsBridge
{
    public sealed record Run(string Status,double? Objective,double? DualBound,double[]? X,double[]? RowDual,double Seconds,bool Mip,int InterruptCalls=0,int Interrupts=0,bool InterruptActive=false);

    public static Run Solve(SparseModel m,bool relax,double timeLimit,int threads,double? interruptAt=null,Action<double,double[]>? onIncumbent=null,long[]? start=null)
    {
        const double inf=1e30;
        double D(int i,double dflt)=>i<0?dflt:m.Pool[i].ToDouble();
        var cost=m.Objective.Select(i=>D(i,0)).ToArray();
        using var h=new HighsNative();
        var log=Environment.GetEnvironmentVariable("WOWDI_HIGHS_LOG");
        h.Set("output_flag",log is not null);if(log is not null){h.Set("log_to_console",false);h.Set("log_file",log);}
        h.Set("time_limit",timeLimit);
        h.Set("threads",threads);
        h.Set("random_seed",1);
        if(!relax)h.Set("mip_rel_gap",0.0);
        var mip=!relax&&m.Integer.Any(b=>b);
        var st=Stopwatch.StartNew();int calls=0,irqs=0;bool active=false;
        var ok=h.Pass(m.Columns,m.Rows,m.Maximize,m.ObjectiveOffset<0?0:m.Pool[m.ObjectiveOffset].ToDouble(),cost,
            m.ColLower.Select(i=>D(i,-inf)).ToArray(),m.ColUpper.Select(i=>D(i,inf)).ToArray(),
            m.RowLower.Select(i=>D(i,-inf)).ToArray(),m.RowUpper.Select(i=>D(i,inf)).ToArray(),m.RowStart[..(m.Rows+1)],m.ColIndex,
            m.ValueIndex.Select(i=>m.Pool[i].ToDouble()).ToArray(),mip?m.Integer.Select(b=>b?1:0).ToArray():null);
        if(!ok)return new("passError",null,null,null,null,0,mip);
        if(mip&&start is not null&&start.Length==m.Columns)h.SetStart(start.Select(v=>(double)v).ToArray());
        using(var irq=interruptAt is {} ia?new HighsInterrupt(h,TimeSpan.FromSeconds(ia),onIncumbent):null)
        {
            h.Run();
            calls=irq?.Calls??0;irqs=irq?.Interrupts??0;active=irq?.Active??false;
            if(irq is not null)Console.Error.WriteLine($"IRQ byType=[{string.Join(',',irq.ByType.Select((c,t)=>(c,t)).Where(z=>z.c>0).Select(z=>z.t+":"+z.c))}] last={irq.LastCallSeconds:F2}s firstInterrupt={irq.FirstInterruptSeconds:F2}s returned={st.Elapsed.TotalSeconds:F2}s");
        }
        var secs=st.Elapsed.TotalSeconds;
        var ms=h.ModelStatus;var (cv,rd)=h.Solution();
        var x=cv.Length==m.Columns&&cv.All(double.IsFinite)&&ms is not ("kInfeasible" or "kNotset" or "kModelError" or "kLoadError")&&h.IntInfo("primal_solution_status") is >0?cv:null;
        var duals=!mip&&rd.Length==m.Rows&&ms=="kOptimal"?rd:null;
        double? obj=x is null?null:h.Info("objective_function_value");var dbv=h.Info("mip_dual_bound");double? db=mip&&dbv is {} d0&&double.IsFinite(d0)?d0:null;
        return new(ms,obj,db,x,duals,secs,mip,calls,irqs,active);
    }
}
