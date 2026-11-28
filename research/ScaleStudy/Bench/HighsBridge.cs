using System.Diagnostics;
using Highs;
using WowDi.Research.Sparse;

namespace ScaleBench;

/// <summary>RESEARCH harness: passes a SparseModel to HiGHS 1.16. The engine receives binary64 data (rationals rounded to
/// nearest); exactness is restored afterwards by the independent sparse verifier and the exact safe bound.</summary>
public static class HighsBridge
{
    public sealed record Run(string Status,double? Objective,double? DualBound,double[]? X,double[]? RowDual,double Seconds,bool Mip,int InterruptCalls=0,int Interrupts=0,bool InterruptActive=false);

    public static Run Solve(SparseModel m,bool relax,double timeLimit,int threads,double? interruptAt=null,Action<double,double[]>? onIncumbent=null)
    {
        const double inf=1e30;
        double D(int i,double dflt)=>i<0?dflt:m.Pool[i].ToDouble();
        var cost=m.Objective.Select(i=>D(i,0)).ToArray();
        var model=new HighsModel(cost,m.ColLower.Select(i=>D(i,-inf)).ToArray(),m.ColUpper.Select(i=>D(i,inf)).ToArray(),
            m.RowLower.Select(i=>D(i,-inf)).ToArray(),m.RowUpper.Select(i=>D(i,inf)).ToArray(),m.RowStart[..m.Rows],m.ColIndex,
            m.ValueIndex.Select(i=>m.Pool[i].ToDouble()).ToArray(),relax?null:m.Integer.Select(b=>b?1:0).ToArray(),
            m.ObjectiveOffset<0?0:m.Pool[m.ObjectiveOffset].ToDouble(),HighsMatrixFormat.kRowwise,
            m.Maximize?HighsObjectiveSense.kMaximize:HighsObjectiveSense.kMinimize);
        using var h=new HighsLpSolver();
        var log=Environment.GetEnvironmentVariable("WOWDI_HIGHS_LOG");
        h.setBoolOptionValue("output_flag",log is null?0:1);if(log is not null){h.setBoolOptionValue("log_to_console",0);h.setStringOptionValue("log_file",log);}
        h.setDoubleOptionValue("time_limit",timeLimit);
        h.setIntOptionValue("threads",threads);
        h.setIntOptionValue("random_seed",1);
        if(!relax)h.setDoubleOptionValue("mip_rel_gap",0.0);
        var mip=!relax&&m.Integer.Any(b=>b);
        var st=Stopwatch.StartNew();int calls=0,irqs=0;bool active=false;
        var pass=mip?h.passMip(model):h.passLp(model);
        if(pass==HighsStatus.kError)return new("passError",null,null,null,null,0,mip);
        using(var irq=interruptAt is {} ia?new HighsInterrupt(h,TimeSpan.FromSeconds(ia),onIncumbent):null)
        {
            h.run();
            calls=irq?.Calls??0;irqs=irq?.Interrupts??0;active=irq?.Active??false;
            if(irq is not null)Console.Error.WriteLine($"IRQ byType=[{string.Join(',',irq.ByType.Select((c,t)=>(c,t)).Where(z=>z.c>0).Select(z=>z.t+":"+z.c))}] last={irq.LastCallSeconds:F2}s firstInterrupt={irq.FirstInterruptSeconds:F2}s returned={st.Elapsed.TotalSeconds:F2}s");
        }
        var secs=st.Elapsed.TotalSeconds;
        var ms=h.GetModelStatus();var info=h.getInfo();var sol=h.getSolution();
        var x=sol.colvalue is {Length:>0} cv&&cv.Length==m.Columns&&cv.All(double.IsFinite)&&ms is not HighsModelStatus.kInfeasible?cv:null;
        var duals=!mip&&sol.rowdual is {Length:>0} rd&&rd.Length==m.Rows?rd:null;
        double? obj=x is null?null:info.ObjectiveValue;double? db=mip&&double.IsFinite(info.DualBound)?info.DualBound:null;
        return new(ms.ToString(),obj,db,x,duals,secs,mip,calls,irqs,active);
    }
}
