using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Highs;

namespace ScaleBench;

/// <summary>Native cooperative interrupt for HiGHS 1.16 (C API Highs_setCallback / Highs_startCallback). The managed
/// Highs.Native wrapper does not expose callbacks; the solver handle is read from its private field. At the deadline the
/// callback sets HighsCallbackDataIn.user_interrupt (first field, int) so HiGHS stops cleanly and keeps its incumbent,
/// instead of overrunning time_limit and being killed by the process boundary (which discards everything).
/// Callback types used (HConst.h v1.16.0): 1 simplex, 2 IPM, 6 MIP interrupt.</summary>
public sealed class HighsInterrupt:IDisposable
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void Callback(int type,IntPtr message,IntPtr dataOut,IntPtr dataIn,IntPtr user);
    [DllImport("highs",CallingConvention=CallingConvention.Cdecl)] private static extern int Highs_setCallback(IntPtr highs,Callback cb,IntPtr user);
    [DllImport("highs",CallingConvention=CallingConvention.Cdecl)] private static extern int Highs_startCallback(IntPtr highs,int type);
    [DllImport("highs",CallingConvention=CallingConvention.Cdecl)] private static extern int Highs_stopCallback(IntPtr highs,int type);
    private static readonly FieldInfo Handle=typeof(HighsLpSolver).GetField("highs",BindingFlags.NonPublic|BindingFlags.Instance)
        ??throw new MissingFieldException("HighsLpSolver.highs");
    private readonly Callback _keep;   // keep the delegate alive while native code may call it
    private readonly IntPtr _h;
    private readonly long _deadline;
    public int Calls,Interrupts;
    public bool Active {get;}

    public HighsInterrupt(HighsLpSolver solver,TimeSpan after)
    {
        _h=(IntPtr)Handle.GetValue(solver)!;
        _deadline=Stopwatch.GetTimestamp()+(long)(after.TotalSeconds*Stopwatch.Frequency);
        _keep=(type,_,_,dataIn,_)=>
        {
            Interlocked.Increment(ref Calls);
            if(dataIn!=IntPtr.Zero&&Stopwatch.GetTimestamp()>=_deadline){Marshal.WriteInt32(dataIn,0,1);Interlocked.Increment(ref Interrupts);}
        };
        Active=Highs_setCallback(_h,_keep,IntPtr.Zero)==0;
        if(Active)foreach(var t in new[]{1,2,6})Active&=Highs_startCallback(_h,t)==0;
    }
    public void Dispose(){foreach(var t in new[]{1,2,6})Highs_stopCallback(_h,t);GC.KeepAlive(_keep);}
}
