using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace WowDi.Research.Engine;

/// <summary>Linux process-tree helpers over /proc (no external tools). A process is identified by (pid, start time in
/// clock ticks) so that a recycled pid is never mistaken for one of ours.</summary>
public static class ProcTree
{
    public readonly record struct Proc(int Pid,int PPid,long Start);

    public static Dictionary<int,Proc> Snapshot()
    {
        var map=new Dictionary<int,Proc>();
        if(!OperatingSystem.IsLinux())return map;
        foreach(var d in Directory.EnumerateDirectories("/proc"))
        {
            if(!int.TryParse(Path.GetFileName(d),NumberStyles.None,CultureInfo.InvariantCulture,out var pid))continue;
            if(Stat(pid) is {} p)map[pid]=p;
        }
        return map;
    }

    public static Proc? Stat(int pid)
    {
        try
        {
            var s=File.ReadAllText($"/proc/{pid}/stat");var r=s.LastIndexOf(')');
            var f=s[(r+2)..].Split(' ');   // f[0]=state f[1]=ppid ... f[19]=starttime
            return new Proc(pid,int.Parse(f[1],CultureInfo.InvariantCulture),long.Parse(f[19],CultureInfo.InvariantCulture));
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or FormatException or IndexOutOfRangeException){return null;}
    }

    public static List<Proc> Descendants(int root,Dictionary<int,Proc>? snap=null)
    {
        snap??=Snapshot();var kids=snap.Values.ToLookup(p=>p.PPid);var res=new List<Proc>();var q=new Queue<int>([root]);
        while(q.Count>0)foreach(var c in kids[q.Dequeue()]){res.Add(c);q.Enqueue(c.Pid);}
        return res;
    }

    public static bool Alive(Proc p)=>Stat(p.Pid) is {} s&&s.Start==p.Start&&!Zombie(p.Pid);
    private static bool Zombie(int pid){try{var s=File.ReadAllText($"/proc/{pid}/stat");return s[(s.LastIndexOf(')')+2)]=='Z';}catch(IOException){return false;}}

    public static long RssBytes(int pid)
    {
        try{var f=File.ReadAllText($"/proc/{pid}/statm").Split(' ');return long.Parse(f[1],CultureInfo.InvariantCulture)*Environment.SystemPageSize;}
        catch(Exception ex) when(ex is IOException or FormatException or IndexOutOfRangeException or UnauthorizedAccessException){return 0;}
    }

    public static void Kill(Proc p){if(Alive(p))try{Process.GetProcessById(p.Pid).Kill();}catch(Exception ex) when(ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception){}}

    /// <summary>Open file descriptors of this process (leak checks).</summary>
    public static int OpenFds()=>OperatingSystem.IsLinux()?Directory.GetFiles("/proc/self/fd").Length:Process.GetCurrentProcess().HandleCount;
}

/// <summary>Windows Job Object: the worker and every process it starts live in one job with a hard commit limit and
/// kill-on-close, so the whole tree dies with the job handle (also when the supervisor itself dies).</summary>
public sealed class WinJob:IDisposable
{
    private nint _h;
    public WinJob(long memoryLimitBytes,int maxProcesses=32)
    {
        _h=CreateJobObjectW(0,null);if(_h==0)throw new System.ComponentModel.Win32Exception();
        var info=new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
        info.BasicLimitInformation.LimitFlags=JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE|JOB_OBJECT_LIMIT_JOB_MEMORY|JOB_OBJECT_LIMIT_ACTIVE_PROCESS;
        info.BasicLimitInformation.ActiveProcessLimit=(uint)Math.Max(1,maxProcesses);   // no process explosions inside the job
        info.JobMemoryLimit=(nuint)memoryLimitBytes;
        if(!SetInformationJobObject(_h,9,ref info,Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>()))throw new System.ComponentModel.Win32Exception();
    }
    public void Assign(Process p){if(!AssignProcessToJobObject(_h,p.Handle))throw new System.ComponentModel.Win32Exception();}
    public void Terminate(){if(_h!=0)TerminateJobObject(_h,137);}
    public long PeakMemory
    {
        get{var info=new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();return QueryInformationJobObject(_h,9,ref info,Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>(),0)?(long)info.PeakJobMemoryUsed:0;}
    }
    public int ActiveProcesses
    {
        get{var a=new JOBOBJECT_BASIC_ACCOUNTING_INFORMATION();return QueryAccounting(_h,1,ref a,Marshal.SizeOf<JOBOBJECT_BASIC_ACCOUNTING_INFORMATION>(),0)?(int)a.ActiveProcesses:-1;}
    }
    public void Dispose(){if(_h!=0){CloseHandle(_h);_h=0;}}

    const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE=0x2000,JOB_OBJECT_LIMIT_JOB_MEMORY=0x200,JOB_OBJECT_LIMIT_ACTIVE_PROCESS=0x8;
    [StructLayout(LayoutKind.Sequential)] struct JOBOBJECT_BASIC_LIMIT_INFORMATION
    { public long PerProcessUserTimeLimit,PerJobUserTimeLimit;public uint LimitFlags;public nuint MinimumWorkingSetSize,MaximumWorkingSetSize;public uint ActiveProcessLimit;public nuint Affinity;public uint PriorityClass,SchedulingClass; }
    [StructLayout(LayoutKind.Sequential)] struct IO_COUNTERS{public ulong a,b,c,d,e,f;}
    [StructLayout(LayoutKind.Sequential)] struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    { public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;public IO_COUNTERS IoInfo;public nuint ProcessMemoryLimit,JobMemoryLimit,PeakProcessMemoryUsed,PeakJobMemoryUsed; }
    [StructLayout(LayoutKind.Sequential)] struct JOBOBJECT_BASIC_ACCOUNTING_INFORMATION
    { public long TotalUserTime,TotalKernelTime,ThisPeriodTotalUserTime,ThisPeriodTotalKernelTime;public uint TotalPageFaultCount,TotalProcesses,ActiveProcesses,TotalTerminatedProcesses; }
    [DllImport("kernel32.dll",SetLastError=true,CharSet=CharSet.Unicode)] static extern nint CreateJobObjectW(nint attr,string? name);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool SetInformationJobObject(nint job,int cls,ref JOBOBJECT_EXTENDED_LIMIT_INFORMATION info,int len);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool QueryInformationJobObject(nint job,int cls,ref JOBOBJECT_EXTENDED_LIMIT_INFORMATION info,int len,nint ret);
    [DllImport("kernel32.dll",SetLastError=true,EntryPoint="QueryInformationJobObject")] static extern bool QueryAccounting(nint job,int cls,ref JOBOBJECT_BASIC_ACCOUNTING_INFORMATION info,int len,nint ret);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool AssignProcessToJobObject(nint job,nint proc);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool TerminateJobObject(nint job,uint code);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool CloseHandle(nint h);
}
