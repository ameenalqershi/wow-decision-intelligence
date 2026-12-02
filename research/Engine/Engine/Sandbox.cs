using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace WowDi.Research.Engine;

public enum SandboxMode{Off,Auto,Required}

/// <summary>Linux worker sandbox (phase 8): every worker runs as a transient systemd service with hard cgroup v2 limits
/// (MemoryMax with no swap, TasksMax, CPUQuota, RuntimeMaxSec), no network, no new privileges, a read-only system, and
/// /root, /home, /opt, /srv, /mnt hidden except the worker's binaries (read-only) and its own request directory
/// (read-write). Other requests, other projects and the evidence key are therefore invisible to it. Used when the
/// supervisor runs as root on a systemd host with cgroup v2; otherwise the supervisor falls back to process-level
/// limits (RSS polling) and reports which mode was used.</summary>
public static class LinuxSandbox
{
    private static readonly Lazy<(bool Ok,string Why)> Probe=new(DoProbe);
    public static (bool Ok,string Why) Availability=>Probe.Value;
    static string? Exe(params string[] c)=>c.FirstOrDefault(File.Exists);

    static (bool,string) DoProbe()
    {
        if(!OperatingSystem.IsLinux())return (false,"not Linux");
        if(!Environment.IsPrivilegedProcess)return (false,"supervisor is not root (cannot create transient services)");
        if(Exe("/usr/bin/systemd-run","/bin/systemd-run") is null)return (false,"systemd-run not found");
        if(!File.Exists("/sys/fs/cgroup/cgroup.controllers"))return (false,"cgroup v2 not mounted");
        try
        {
            var psi=new ProcessStartInfo(Exe("/usr/bin/systemd-run","/bin/systemd-run")!){RedirectStandardOutput=true,RedirectStandardError=true,UseShellExecute=false};
            foreach(var a in new[]{"--wait","--pipe","--collect","--quiet","--service-type=exec","-p","PrivateNetwork=yes","-p","MemoryMax=32M","-p","TasksMax=8","/bin/true"})psi.ArgumentList.Add(a);
            using var p=Process.Start(psi)!;
            if(!p.WaitForExit(15000)){p.Kill(true);return (false,"systemd-run probe timed out");}
            return p.ExitCode==0?(true,"systemd transient service + cgroup v2"):(false,$"systemd-run probe failed ({p.ExitCode})");
        }
        catch(Exception ex) when(ex is System.ComponentModel.Win32Exception or InvalidOperationException){return (false,ex.Message);}
    }

    public static string NewUnit(string requestId,string mode)=>
        $"wowdi-w-{new string(requestId.Where(char.IsAsciiLetterOrDigit).Take(24).ToArray())}-{mode}-{Guid.NewGuid().ToString("N")[..8]}";

    /// <summary>Wraps the worker command into systemd-run with the limits and the filesystem view of this request.</summary>
    public static ProcessStartInfo Wrap(string unit,string fileName,IEnumerable<string> args,IDictionary<string,string> env,string requestDir,
        long memoryMb,int cores,int maxTasks,double runtimeMaxSeconds,IEnumerable<string> readOnlyPaths,bool detached=false,uint? user=null)
    {
        var psi=new ProcessStartInfo(Exe("/usr/bin/systemd-run","/bin/systemd-run")!)
            {UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true};
        void P(string kv){psi.ArgumentList.Add("-p");psi.ArgumentList.Add(kv);}
        // attached (supervisor holds the pipe, unit collected on exit) or detached (broker: the unit stays until reaped so its
        // Result — success / exit-code / oom-kill / signal — can be read)
        foreach(var a in detached?new[]{$"--unit={unit}","--service-type=exec",$"--working-directory={requestDir}","--nice=10","--quiet"}
                                 :new[]{$"--unit={unit}","--pipe","--wait","--collect","--service-type=exec",$"--working-directory={requestDir}","--nice=10"})psi.ArgumentList.Add(a);
        if(user is {} u){P($"User={u}");P($"Group={u}");}
        P("CapabilityBoundingSet=");P("AmbientCapabilities=");   // no Linux capabilities at all, even for a root worker
        P($"MemoryMax={memoryMb}M");P("MemorySwapMax=0");P($"TasksMax={maxTasks}");P($"CPUQuota={Math.Max(1,cores)*100}%");
        P($"RuntimeMaxSec={Math.Ceiling(runtimeMaxSeconds).ToString(CultureInfo.InvariantCulture)}");
        P("PrivateNetwork=yes");P("NoNewPrivileges=yes");P("ProtectSystem=strict");P("PrivateDevices=yes");P("ProtectKernelTunables=yes");P("ProtectControlGroups=yes");
        P("RestrictSUIDSGID=yes");P("LockPersonality=yes");
        P("TemporaryFileSystem=/root:ro /home:ro /opt:ro /srv:ro /mnt:ro /media:ro /tmp:ro /var/tmp:ro");
        P("BindReadOnlyPaths="+string.Join(' ',readOnlyPaths.Where(Directory.Exists).Distinct(StringComparer.Ordinal)));
        P($"BindPaths={requestDir}");
        foreach(var (k,v) in env){psi.ArgumentList.Add("--setenv");psi.ArgumentList.Add($"{k}={v}");}
        psi.ArgumentList.Add("--");psi.ArgumentList.Add(fileName);foreach(var a in args)psi.ArgumentList.Add(a);
        return psi;
    }

    public static string CgroupDir(string unit)=>$"/sys/fs/cgroup/system.slice/{unit}.service";
    static string? Text(string unit,string file){try{return File.ReadAllText(Path.Combine(CgroupDir(unit),file));}catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){return null;}}
    public static long MemoryCurrent(string unit)=>long.TryParse(Text(unit,"memory.current")?.Trim(),out var v)?v:0;
    public static long MemoryPeak(string unit)=>long.TryParse(Text(unit,"memory.peak")?.Trim(),out var v)?v:0;
    public static double CpuSeconds(string unit)
    {
        var t=Text(unit,"cpu.stat");if(t is null)return 0;
        foreach(var line in t.Split('\n'))if(line.StartsWith("usage_usec ",StringComparison.Ordinal)&&long.TryParse(line[11..],out var us))return us/1e6;
        return 0;
    }
    public static int[] Procs(string unit)=>Text(unit,"cgroup.procs") is {} t?t.Split('\n',StringSplitOptions.RemoveEmptyEntries).Select(s=>int.Parse(s,CultureInfo.InvariantCulture)).ToArray():[];
    public static bool Exists(string unit)=>Directory.Exists(CgroupDir(unit));

    /// <summary>SIGKILL every process of the unit (the whole cgroup), then stop the unit.</summary>
    public static void Kill(string unit)
    {
        foreach(var args in new[]{new[]{"kill","--signal=SIGKILL","--kill-whom=all",unit+".service"},new[]{"stop",unit+".service"}})
            try{var psi=new ProcessStartInfo("systemctl"){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true};foreach(var a in args)psi.ArgumentList.Add(a);
                using var p=Process.Start(psi)!;if(!p.WaitForExit(10000))p.Kill();}
            catch(Exception ex) when(ex is System.ComponentModel.Win32Exception or InvalidOperationException){}
    }
}

