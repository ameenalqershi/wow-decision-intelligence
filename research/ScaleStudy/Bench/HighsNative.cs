using System.Runtime.InteropServices;

namespace ScaleBench;

/// <summary>Direct, owned binding to the official HiGHS C API (highs_c_api.h) shipped in the Highs.Native package.
/// Replaces the earlier reflection on the managed wrapper's private field: the handle is created and destroyed here,
/// so callbacks receive a handle we own. Callback structures are layout-dependent, therefore callbacks are only
/// enabled when the loaded library reports a version listed in <see cref="CallbackLayoutVerified"/>; any other version
/// still solves (time_limit + external kill remain in force) but runs without the native interrupt.</summary>
public sealed class HighsNative:SafeHandle
{
    // own file name: OR-Tools ships a different HiGHS build also called highs.dll on Windows; sharing the name broke
    // CP-SAT loading in the same process (found by the engine selftest on windows-latest)
    private const string Lib="highs_wowdi";
    public const int Colwise=1,Rowwise=2,Minimize=1,Maximize=-1;
    /// <summary>Versions whose HighsCallbackDataOut/In prefix was checked against HighsCallbackStruct.h.</summary>
    public static readonly (int Major,int Minor)[] CallbackLayoutVerified=[(1,16)];

    [DllImport(Lib)] private static extern IntPtr Highs_create();
    [DllImport(Lib)] private static extern void Highs_destroy(IntPtr h);
    [DllImport(Lib)] private static extern int Highs_versionMajor();
    [DllImport(Lib)] private static extern int Highs_versionMinor();
    [DllImport(Lib)] private static extern int Highs_versionPatch();
    [DllImport(Lib)] private static extern int Highs_passLp(IntPtr h,int nc,int nr,int nz,int fmt,int sense,double offset,
        double[] cost,double[] cl,double[] cu,double[] rl,double[] ru,int[] start,int[] index,double[] value);
    [DllImport(Lib)] private static extern int Highs_passMip(IntPtr h,int nc,int nr,int nz,int fmt,int sense,double offset,
        double[] cost,double[] cl,double[] cu,double[] rl,double[] ru,int[] start,int[] index,double[] value,int[] integrality);
    [DllImport(Lib)] private static extern int Highs_run(IntPtr h);
    [DllImport(Lib)] private static extern int Highs_setSolution(IntPtr h,double[]? cv,double[]? rv,double[]? cd,double[]? rd);
    [DllImport(Lib)] private static extern int Highs_getModelStatus(IntPtr h);
    [DllImport(Lib)] private static extern int Highs_getSolution(IntPtr h,double[]? cv,double[]? cd,double[]? rv,double[]? rd);
    [DllImport(Lib,CharSet=CharSet.Ansi)] private static extern int Highs_getDoubleInfoValue(IntPtr h,string name,out double v);
    [DllImport(Lib,CharSet=CharSet.Ansi)] private static extern int Highs_getIntInfoValue(IntPtr h,string name,out int v);
    [DllImport(Lib,CharSet=CharSet.Ansi)] private static extern int Highs_setDoubleOptionValue(IntPtr h,string name,double v);
    [DllImport(Lib,CharSet=CharSet.Ansi)] private static extern int Highs_setIntOptionValue(IntPtr h,string name,int v);
    [DllImport(Lib,CharSet=CharSet.Ansi)] private static extern int Highs_setBoolOptionValue(IntPtr h,string name,int v);
    [DllImport(Lib,CharSet=CharSet.Ansi)] private static extern int Highs_setStringOptionValue(IntPtr h,string name,string v);

    public static (int Major,int Minor,int Patch) Version=>(Highs_versionMajor(),Highs_versionMinor(),Highs_versionPatch());
    public static bool CallbacksSupported{get{var v=Version;return CallbackLayoutVerified.Contains((v.Major,v.Minor));}}

    private int _cols,_rows;
    public HighsNative():base(IntPtr.Zero,true){SetHandle(Highs_create());if(IsInvalid)throw new InvalidOperationException("Highs_create failed");}
    public override bool IsInvalid=>handle==IntPtr.Zero;
    protected override bool ReleaseHandle(){Highs_destroy(handle);return true;}
    /// <summary>Raw handle for callback registration; valid while this object is alive (callers hold it with using).</summary>
    public IntPtr Raw=>handle;

    private static void Ok(int status,string what){if(status==-1)throw new InvalidOperationException("HiGHS error: "+what);}
    public void Set(string name,double v)=>Ok(Highs_setDoubleOptionValue(handle,name,v),name);
    public void Set(string name,int v)=>Ok(Highs_setIntOptionValue(handle,name,v),name);
    public void Set(string name,bool v)=>Ok(Highs_setBoolOptionValue(handle,name,v?1:0),name);
    public void Set(string name,string v)=>Ok(Highs_setStringOptionValue(handle,name,v),name);

    /// <returns>false on a HiGHS model error (status -1).</returns>
    public bool Pass(int cols,int rows,bool maximize,double offset,double[] cost,double[] cl,double[] cu,double[] rl,double[] ru,
        int[] rowStart,int[] index,double[] value,int[]? integrality)
    {
        _cols=cols;_rows=rows;int sense=maximize?Maximize:Minimize;
        var st=integrality is null
            ?Highs_passLp(handle,cols,rows,value.Length,Rowwise,sense,offset,cost,cl,cu,rl,ru,rowStart,index,value)
            :Highs_passMip(handle,cols,rows,value.Length,Rowwise,sense,offset,cost,cl,cu,rl,ru,rowStart,index,value,integrality);
        return st!=-1;
    }
    public int Run()=>Highs_run(handle);
    /// <summary>MIP start (feasible incumbent supplied by the caller; HiGHS checks it before use).</summary>
    public bool SetStart(double[] x)=>Highs_setSolution(handle,x,null,null,null)!=-1;
    /// <summary>HighsModelStatus as its enum name (HConst.h v1.16).</summary>
    public string ModelStatus=>Highs_getModelStatus(handle) switch
    {
        0=>"kNotset",1=>"kLoadError",2=>"kModelError",3=>"kPresolveError",4=>"kSolveError",5=>"kPostsolveError",6=>"kModelEmpty",
        7=>"kOptimal",8=>"kInfeasible",9=>"kUnboundedOrInfeasible",10=>"kUnbounded",11=>"kObjectiveBound",12=>"kObjectiveTarget",
        13=>"kTimeLimit",14=>"kIterationLimit",15=>"kUnknown",16=>"kSolutionLimit",17=>"kInterrupt",18=>"kMemoryLimit",var s=>"status"+s
    };
    public double? Info(string name)=>Highs_getDoubleInfoValue(handle,name,out var v)==-1?null:v;
    public int? IntInfo(string name)=>Highs_getIntInfoValue(handle,name,out var v)==-1?null:v;
    public (double[] Col,double[] RowDual) Solution()
    {
        var cv=new double[_cols];var cd=new double[_cols];var rv=new double[_rows];var rd=new double[_rows];
        Highs_getSolution(handle,cv,cd,rv,rd);return (cv,rd);
    }
}
