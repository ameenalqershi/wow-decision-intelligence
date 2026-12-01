using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ScaleBench;

/// <summary>Native cooperative interrupt for HiGHS 1.16 (C API Highs_setCallback / Highs_startCallback). The managed
/// Highs.Native wrapper does not expose callbacks; the handle comes from our own <see cref="HighsNative"/> (no reflection),
/// and callbacks are only enabled for library versions whose struct layout was verified. At the deadline the
/// callback sets HighsCallbackDataIn.user_interrupt (first field, int) so HiGHS stops cleanly and keeps its incumbent,
/// instead of overrunning time_limit and being killed by the process boundary (which discards everything).
/// Callback types used (HConst.h v1.16.0): 1 simplex, 2 IPM, 6 MIP interrupt.</summary>
public sealed class HighsInterrupt:IDisposable
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void Callback(int type,IntPtr message,IntPtr dataOut,IntPtr dataIn,IntPtr user);
    [DllImport("highs_wowdi",CallingConvention=CallingConvention.Cdecl)] private static extern int Highs_setCallback(IntPtr highs,Callback cb,IntPtr user);
    [DllImport("highs_wowdi",CallingConvention=CallingConvention.Cdecl)] private static extern int Highs_startCallback(IntPtr highs,int type);
    [DllImport("highs_wowdi",CallingConvention=CallingConvention.Cdecl)] private static extern int Highs_stopCallback(IntPtr highs,int type);
    private readonly Callback _keep;   // keep the delegate alive while native code may call it
    private readonly IntPtr _h;
    private readonly long _deadline;
    [StructLayout(LayoutKind.Sequential)]
    private struct DataOutPrefix   // HighsCallbackStruct.h v1.16.0, fields up to mip_solution_size (HighsInt = int32)
    {
        public IntPtr cbdata;public int log_type;public double running_time;
        public int simplex_iteration_count,ipm_iteration_count,pdlp_iteration_count,qpasm_iteration_count;
        public double objective_function_value;public long mip_node_count,mip_total_lp_iterations;
        public double mip_primal_bound,mip_dual_bound,mip_gap;public IntPtr mip_solution;public int mip_solution_size;
    }
    public int Calls,Interrupts,Incumbents;
    public readonly int[] ByType=new int[16];
    public double LastCallSeconds,FirstInterruptSeconds=-1;
    private readonly long _start=Stopwatch.GetTimestamp();
    public bool Active {get;}

    /// <param name="onIncumbent">Called for every improving MIP solution (type 4) with (objective, x). Lets the host persist
    /// incumbents progressively so that a forced kill of the process (when HiGHS ignores time_limit and the interrupt, e.g.
    /// inside root cut separation) loses nothing.</param>
    public HighsInterrupt(HighsNative solver,TimeSpan after,Action<double,double[]>? onIncumbent=null)
    {
        _h=solver.Raw;
        _deadline=Stopwatch.GetTimestamp()+(long)(after.TotalSeconds*Stopwatch.Frequency);
        _keep=(type,_,dataOut,dataIn,_)=>
        {
            Interlocked.Increment(ref Calls);if(type is >=0 and <16)Interlocked.Increment(ref ByType[type]);
            var now=Stopwatch.GetTimestamp();LastCallSeconds=(now-_start)/(double)Stopwatch.Frequency;
            if(type==4&&onIncumbent is not null&&dataOut!=IntPtr.Zero)
            {
                var o=Marshal.PtrToStructure<DataOutPrefix>(dataOut);
                if(o.mip_solution!=IntPtr.Zero&&o.mip_solution_size>0)
                {var x=new double[o.mip_solution_size];Marshal.Copy(o.mip_solution,x,0,x.Length);Incumbents++;onIncumbent(o.objective_function_value,x);}
                return;
            }
            if(dataIn!=IntPtr.Zero&&Stopwatch.GetTimestamp()>=_deadline){Marshal.WriteInt32(dataIn,0,1);if(Interlocked.Increment(ref Interrupts)==1)FirstInterruptSeconds=LastCallSeconds;}
        };
        _types=onIncumbent is null?[1,2,6]:[1,2,4,6];
        if(!HighsNative.CallbacksSupported){_types=[];Active=false;return;}   // unverified layout: never write into native memory
        Active=Highs_setCallback(_h,_keep,IntPtr.Zero)==0;
        if(Active)foreach(var t in _types)Active&=Highs_startCallback(_h,t)==0;
    }
    private readonly int[] _types;
    public void Dispose(){foreach(var t in _types)Highs_stopCallback(_h,t);GC.KeepAlive(_keep);}
}
