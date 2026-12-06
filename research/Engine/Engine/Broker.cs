using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace WowDi.Research.Engine;

/// <summary>Broker configuration (set by the operator, never by a client): who may connect, where request directories may
/// live, the worker executable, and hard caps on what a client may ask for.</summary>
public sealed record BrokerConfig(IReadOnlyList<string> AllowedRoots,IReadOnlyList<uint> AllowedUids,string WorkerFile,IReadOnlyList<string> WorkerPrefixArgs,
    long MaxMemoryMb=4096,int MaxCores=2,double MaxDeadlineSeconds=3600,int MaxTasks=256,bool AllowFaultInjection=false);

/// <summary>Phase 9 least-privilege isolation: the only privileged component. A supervisor running as an ordinary user asks
/// it, over a Unix socket, to start/inspect/kill a sandboxed worker for one of ITS OWN request directories. The broker
/// authenticates the caller with the kernel's peer credentials (SO_PEERCRED), accepts a fixed small protocol, validates every
/// field against its own configuration (real path inside an allowed root, owned by the caller, no symlinks; limits within
/// caps; executable chosen by the broker, not the client), runs the worker AS THE CALLER'S UID with no capabilities in the
/// same systemd/cgroup sandbox, and only touches units it started itself.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("linux")]
public sealed class IsolationBroker(string socketPath,BrokerConfig cfg)
{
    public sealed record Request(string Op,string? RequestDir=null,string? Mode=null,double BudgetSeconds=0,double DeadlineSeconds=0,long MemoryMb=0,int Cores=1,
        bool Faults=false,string? Unit=null);
    public sealed record Response(bool Ok,string? Error=null,string? Unit=null,string? State=null,string? Result=null,int? ExitStatus=null,long MemoryPeak=0,double CpuSeconds=0,int Procs=0);

    private readonly HashSet<string> _units=new(StringComparer.Ordinal);private readonly object _gate=new();
    static readonly JsonSerializerOptions Wire=new(Json.Options){WriteIndented=false};   // one JSON document per line

    public async Task Run(CancellationToken ct)
    {
        if(File.Exists(socketPath))File.Delete(socketPath);
        using var listener=new Socket(AddressFamily.Unix,SocketType.Stream,ProtocolType.Unspecified);
        listener.Bind(new UnixDomainSocketEndPoint(socketPath));
        File.SetUnixFileMode(socketPath,(UnixFileMode)0b110_110_110);   // reachable; callers are authenticated by uid, not by file mode
        listener.Listen(16);
        while(!ct.IsCancellationRequested)
        {
            Socket c;try{c=await listener.AcceptAsync(ct);}catch(OperationCanceledException){break;}
            _=Task.Run(()=>Serve(c));
        }
        try{File.Delete(socketPath);}catch(IOException){}
    }

    private void Serve(Socket c)
    {
        using(c)using(var ns=new NetworkStream(c))using(var r=new StreamReader(ns))using(var w=new StreamWriter(ns){AutoFlush=true})
        {
            Response resp;
            try
            {
                var uid=PeerUid(c);
                var line=r.ReadLine();
                if(uid is null)resp=new(false,"peer credentials unavailable");
                else if(!cfg.AllowedUids.Contains(uid.Value))resp=new(false,$"uid {uid} is not allowed");
                else if(line is null||line.Length>8192)resp=new(false,"malformed request");
                else{var req=JsonSerializer.Deserialize<Request>(line,Wire);resp=req is null?new(false,"malformed request"):Handle(req,uid.Value);}
            }
            catch(Exception ex) when(ex is JsonException or IOException or InvalidOperationException or ArgumentException){resp=new(false,"rejected: "+ex.GetType().Name);}
            try{w.WriteLine(JsonSerializer.Serialize(resp,Wire));}catch(IOException){}
        }
    }

    public Response Handle(Request q,uint uid)
    {
        switch(q.Op)
        {
            case "launch":
            {
                if(q.RequestDir is null||q.Mode is not ("main" or "fallback" or "escalation"))return new(false,"requestDir and mode main|fallback|escalation are required");
                var why=CheckDir(q.RequestDir,q.Mode,uid,out var realDir);if(why is not null)return new(false,why);
                if(q.MemoryMb<64||q.MemoryMb>cfg.MaxMemoryMb)return new(false,$"memory must be 64..{cfg.MaxMemoryMb} MB");
                if(q.Cores<1||q.Cores>cfg.MaxCores)return new(false,$"cores must be 1..{cfg.MaxCores}");
                if(!(q.DeadlineSeconds>0&&q.DeadlineSeconds<=cfg.MaxDeadlineSeconds&&q.BudgetSeconds>0&&q.BudgetSeconds<=q.DeadlineSeconds))return new(false,"budget/deadline out of range");
                if(q.Faults&&!cfg.AllowFaultInjection)return new(false,"fault injection is not allowed by this broker");
                var unit=LinuxSandbox.NewUnit(Path.GetFileName(realDir),q.Mode);var modeDir=Path.Combine(realDir,q.Mode);
                var env=new Dictionary<string,string>
                {
                    ["DOTNET_GCHeapHardLimit"]=Math.Max(64L<<20,(q.MemoryMb<<20)*6/10).ToString("X",CultureInfo.InvariantCulture),
                    ["DOTNET_PROCESSOR_COUNT"]=q.Cores.ToString(CultureInfo.InvariantCulture),["DOTNET_gcServer"]="0",["DOTNET_DbgEnableMiniDump"]="0",
                    ["DOTNET_EnableDiagnostics"]="0",["DOTNET_NOLOGO"]="1",["HOME"]=realDir,["TMPDIR"]=modeDir,[EngineWorker.HeartbeatFileVar]=Path.Combine(modeDir,"heartbeat"),
                };
                if(Environment.GetEnvironmentVariable("DOTNET_ROOT") is {Length:>0} dr)env["DOTNET_ROOT"]=dr;
                if(q.Faults)env[EngineWorker.FaultSwitch]="1";
                var ro=new List<string>{Path.GetDirectoryName(Path.GetFullPath(cfg.WorkerFile))!};
                ro.AddRange(cfg.WorkerPrefixArgs.Where(File.Exists).Select(f=>Path.GetDirectoryName(Path.GetFullPath(f))!));
                if(env.TryGetValue("DOTNET_ROOT",out var root))ro.Add(root);
                var psi=LinuxSandbox.Wrap(unit,cfg.WorkerFile,cfg.WorkerPrefixArgs.Concat(["worker",realDir,q.Mode]),env,realDir,q.MemoryMb,q.Cores,cfg.MaxTasks,q.DeadlineSeconds+10,ro,
                    detached:true,user:uid);
                psi.RedirectStandardInput=false;
                using var p=Process.Start(psi)!;p.StandardOutput.ReadToEnd();var err=p.StandardError.ReadToEnd();p.WaitForExit(15000);
                if(p.ExitCode!=0)return new(false,"systemd-run failed: "+err.Trim());
                lock(_gate)_units.Add(unit);
                return new(true,Unit:unit);
            }
            case "status" or "kill" or "reap":
            {
                if(q.Unit is null)return new(false,"unit required");
                lock(_gate)if(!_units.Contains(q.Unit))return new(false,"unknown unit (a broker only acts on units it started)");
                if(q.Op=="kill"){LinuxSandbox.Kill(q.Unit);return new(true,Unit:q.Unit);}
                if(q.Op=="reap"){Systemctl("reset-failed",q.Unit+".service");Systemctl("stop",q.Unit+".service");lock(_gate)_units.Remove(q.Unit);return new(true,Unit:q.Unit);}
                var show=Systemctl("show",q.Unit+".service","-p","ActiveState","-p","Result","-p","ExecMainStatus");
                string? V(string k)=>show.Split('\n').FirstOrDefault(l=>l.StartsWith(k+"=",StringComparison.Ordinal))?[(k.Length+1)..].Trim();
                return new(true,Unit:q.Unit,State:V("ActiveState"),Result:V("Result"),ExitStatus:int.TryParse(V("ExecMainStatus"),out var es)?es:null,
                    MemoryPeak:LinuxSandbox.MemoryPeak(q.Unit),CpuSeconds:LinuxSandbox.CpuSeconds(q.Unit),Procs:LinuxSandbox.Procs(q.Unit).Length);
            }
            default:return new(false,"unknown operation");
        }
    }

    /// <summary>The directory must resolve (no symlink anywhere) inside an allowed root, belong to the caller, and contain
    /// the request and the job file written by the caller.</summary>
    private string? CheckDir(string dir,string mode,uint uid,out string realDir)
    {
        realDir="";
        if(!Path.IsPathRooted(dir))return "requestDir must be absolute";
        var full=Path.GetFullPath(dir);
        if(!cfg.AllowedRoots.Any(rt=>full.StartsWith(Path.GetFullPath(rt).TrimEnd('/')+"/",StringComparison.Ordinal)))return "requestDir outside the allowed roots";
        for(var d=new DirectoryInfo(full);d is not null&&cfg.AllowedRoots.All(rt=>Path.GetFullPath(rt).TrimEnd('/')!=d.FullName.TrimEnd('/'));d=d.Parent)
            if(d.LinkTarget is not null)return "symbolic links are not allowed in requestDir";
        if(!Directory.Exists(full))return "requestDir does not exist";
        foreach(var f in new[]{full,Path.Combine(full,"request.json"),Path.Combine(full,mode),Path.Combine(full,mode,"job.json")})
        {
            if(!Path.Exists(f))return $"missing {Path.GetFileName(f)}";
            if(new FileInfo(f).LinkTarget is not null)return "symbolic links are not allowed";
            if(Owner(f)!=uid)return $"{f} is not owned by the caller";
        }
        realDir=full;return null;
    }

    private static string Systemctl(params string[] args)
    {
        var psi=new ProcessStartInfo("systemctl"){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true};foreach(var a in args)psi.ArgumentList.Add(a);
        using var p=Process.Start(psi)!;var o=p.StandardOutput.ReadToEnd();p.WaitForExit(10000);return o;
    }

    [StructLayout(LayoutKind.Sequential)] struct Ucred{public int Pid;public uint Uid;public uint Gid;}
    [DllImport("libc",SetLastError=true)] static extern int getsockopt(nint fd,int level,int name,ref Ucred val,ref int len);
    public static uint? PeerUid(Socket s)
    {
        var u=new Ucred();int len=Marshal.SizeOf<Ucred>();
        return getsockopt(s.Handle,1/*SOL_SOCKET*/,17/*SO_PEERCRED*/,ref u,ref len)==0?u.Uid:null;
    }
    static uint Owner(string path)
    {
        // Mono.Unix is not available: read the owner via 'stat -c %u' (no shell, fixed argument)
        var psi=new ProcessStartInfo("stat"){UseShellExecute=false,RedirectStandardOutput=true};psi.ArgumentList.Add("-c");psi.ArgumentList.Add("%u");psi.ArgumentList.Add(path);
        using var p=Process.Start(psi)!;var o=p.StandardOutput.ReadToEnd().Trim();p.WaitForExit(5000);return uint.Parse(o,CultureInfo.InvariantCulture);
    }

    /// <summary>Client side (used by an unprivileged supervisor).</summary>
    public static Response Call(string socketPath,Request q)
    {
        using var s=new Socket(AddressFamily.Unix,SocketType.Stream,ProtocolType.Unspecified);
        s.Connect(new UnixDomainSocketEndPoint(socketPath));
        using var ns=new NetworkStream(s);using var w=new StreamWriter(ns){AutoFlush=true};using var r=new StreamReader(ns);
        w.WriteLine(JsonSerializer.Serialize(q,Wire));
        return JsonSerializer.Deserialize<Response>(r.ReadLine()??"{}",Wire)??new(false,"no response");
    }
}
