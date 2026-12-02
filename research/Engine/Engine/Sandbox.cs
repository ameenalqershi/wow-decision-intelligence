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
        long memoryMb,int cores,int maxTasks,double runtimeMaxSeconds,IEnumerable<string> readOnlyPaths)
    {
        var psi=new ProcessStartInfo(Exe("/usr/bin/systemd-run","/bin/systemd-run")!)
            {UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true};
        void P(string kv){psi.ArgumentList.Add("-p");psi.ArgumentList.Add(kv);}
        foreach(var a in new[]{$"--unit={unit}","--pipe","--wait","--collect","--service-type=exec",$"--working-directory={requestDir}","--nice=10"})psi.ArgumentList.Add(a);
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

/// <summary>Tamper-evidence for stored decisions (phase 8). SHA-256 manifests only detect accidental corruption: anyone
/// who can edit a file can also recompute its hash. The manifest is therefore signed with HMAC-SHA256 under a key held by
/// the supervisor only (0600 file outside every worker's view in the Linux sandbox). Verification needs the same key.</summary>
public static class EvidenceSigner
{
    public static string DefaultKeyPath=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData,Environment.SpecialFolderOption.Create),"wowdi-engine","evidence.key");

    public static byte[] LoadOrCreateKey(string? path=null)
    {
        path??=DefaultKeyPath;
        if(File.Exists(path))return File.ReadAllBytes(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var key=RandomNumberGenerator.GetBytes(32);
        using(var fs=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))fs.Write(key);
        if(!OperatingSystem.IsWindows())File.SetUnixFileMode(path,UnixFileMode.UserRead|UnixFileMode.UserWrite);
        return key;
    }

    public static string KeyId(byte[] key)=>Convert.ToHexStringLower(SHA256.HashData(key))[..16];

    public static void Sign(string dir,byte[] key)
    {
        var sums=File.ReadAllBytes(Path.Combine(dir,"SHA256SUMS"));
        File.WriteAllText(Path.Combine(dir,"SHA256SUMS.sig"),$"hmac-sha256 key={KeyId(key)} {Convert.ToHexStringLower(HMACSHA256.HashData(key,sums))}\n");
    }

    /// <summary>Checks the signature AND every file hash; returns the list of problems (empty = intact and authentic).</summary>
    public static List<string> Verify(string dir,byte[] key)
    {
        var bad=new List<string>();var sumsPath=Path.Combine(dir,"SHA256SUMS");var sigPath=Path.Combine(dir,"SHA256SUMS.sig");
        if(!File.Exists(sumsPath)||!File.Exists(sigPath)){bad.Add("manifest or signature missing");return bad;}
        var sums=File.ReadAllBytes(sumsPath);var parts=File.ReadAllText(sigPath).Trim().Split(' ');
        if(parts.Length!=3||parts[0]!="hmac-sha256"||parts[1]!="key="+KeyId(key))bad.Add("signature format or key id mismatch");
        else if(!CryptographicOperations.FixedTimeEquals(Convert.FromHexString(parts[2]),HMACSHA256.HashData(key,sums)))bad.Add("manifest signature invalid (manifest edited)");
        var listed=new HashSet<string>(StringComparer.Ordinal);
        foreach(var line in Encoding.UTF8.GetString(sums).Split('\n',StringSplitOptions.RemoveEmptyEntries))
        {
            var sp=line.IndexOf("  ",StringComparison.Ordinal);if(sp<0){bad.Add("bad manifest line");continue;}
            var rel=line[(sp+2)..];listed.Add(rel);var f=Path.Combine(dir,rel);
            if(!File.Exists(f))bad.Add("missing: "+rel);
            else if(Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(f)))!=line[..sp])bad.Add("hash mismatch: "+rel);
        }
        foreach(var f in Directory.GetFiles(dir,"*",SearchOption.AllDirectories))
        {var rel=Path.GetRelativePath(dir,f).Replace('\\','/');if(rel is not ("SHA256SUMS" or "SHA256SUMS.sig")&&!listed.Contains(rel))bad.Add("unlisted file: "+rel);}
        return bad;
    }
}
