using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace WowDi.Research.Engine;

/// <summary>What the supervisor hands a worker (job.json in the request directory).</summary>
public sealed record WorkerJob(string RequestId,string Family,string Mode,double BudgetSeconds,string? Fault);

/// <summary>What a worker hands back (envelope.json, written atomically). Untrusted by the supervisor: the candidate is
/// re-verified exactly and the identity fields are checked before anything is used.</summary>
public sealed record WorkerEnvelope(string RequestId,string Family,string Mode,FamilyRun Run,StageTimes Times);

/// <summary>Worker process entry (<c>wowdi-engine worker &lt;requestDir&gt; &lt;mode&gt;</c>). One request per process. Protocol
/// on stdout: "HB" every 200 ms (heartbeat; also flushes the newest pending incumbent), "DONE" after the envelope is
/// written. The worker exits on its own when the supervisor disappears (stdin reaches EOF or stdout breaks).</summary>
public static class EngineWorker
{
    public const string FaultSwitch="WOWDI_ENGINE_FAULTS",HeartbeatFileVar="WOWDI_HEARTBEAT_FILE";
    /// <summary>Injected faults (only honoured when the supervisor sets <see cref="FaultSwitch"/>=1, i.e. in tests).</summary>
    public static readonly string[] Faults=["crash-start","exit-silently","hang-before-solve","hang-before-result","freeze","crash-after-incumbent",
        "corrupt-journal","oom-managed","oom-native","disk-fill","close-pipe","spawn-children","forge-objective","forge-bound","forge-plan","wrong-id","garbage-envelope","fork-bomb","escape","drop-bound"];

    private static volatile bool _beat=true;

    public static int Main(string requestDir,string mode)
    {
        var job=JsonSerializer.Deserialize<WorkerJob>(File.ReadAllBytes(Path.Combine(requestDir,mode,"job.json")),Json.Options)!;
        var dir=Path.Combine(requestDir,mode);
        var fault=Environment.GetEnvironmentVariable(FaultSwitch)=="1"?job.Fault:null;
        var stdout=Console.Out;
        // broker mode (phase 9): no pipe to the supervisor; heartbeats and DONE go to a file in the worker's own directory
        var hbFile=Environment.GetEnvironmentVariable(HeartbeatFileVar);
        long beatNo=0;var sig=new object();bool done=false;
        void Signal(string what)
        {
            lock(sig)
            {
                if(done)return;   // nothing may overwrite DONE
                if(what=="DONE")done=true;
                if(hbFile is null){lock(stdout){stdout.WriteLine(what);stdout.Flush();}return;}
                var tmp=hbFile+".tmp";File.WriteAllText(tmp,$"{what} {++beatNo}");File.Move(tmp,hbFile,true);
            }
        }
        var hb=new Thread(()=>
        {
            try{while(true){if(_beat){Incumbent.Flush();Signal("HB");}Thread.Sleep(200);}}
            catch(Exception ex) when(ex is IOException or ObjectDisposedException){Environment.Exit(74);}   // supervisor gone
        }){IsBackground=true,Name="heartbeat"};
        hb.Start();
        if(hbFile is null)new Thread(()=>
        {
            try{var s=Console.OpenStandardInput();var b=new byte[64];while(s.Read(b,0,b.Length)>0){}}catch(IOException){}
            Environment.Exit(75);   // stdin EOF: the supervisor died or detached -> never run on as an orphan
        }){IsBackground=true,Name="parent-watch"}.Start();   // broker mode: RuntimeMaxSec + supervisor recovery bound the lifetime

        var bytes=File.ReadAllBytes(Path.Combine(requestDir,"request.json"));
        var engine=new StandaloneEngine(dir);
        if(engine.Precheck(bytes,out var req) is not null||req is null){Console.Error.WriteLine("request rejected by the worker's precheck");return 64;}
        var writer=new JournalWriter(Path.Combine(dir,"journal.jsonl"),Fingerprint.Of(req));Incumbent.Attach(writer);
        switch(fault)
        {
            case "crash-start":Environment.FailFast("injected fault: crash at start");break;
            case "exit-silently":Environment.Exit(0);break;
            case "freeze":_beat=false;Thread.Sleep(Timeout.Infinite);break;
            case "close-pipe":_beat=false;CloseStdout();Thread.Sleep(Timeout.Infinite);break;
            case "oom-managed":{var keep=new List<byte[]>();while(true){var a=new byte[16<<20];Array.Fill(a,(byte)1);keep.Add(a);}}
            case "oom-native":{var src=new byte[16<<20];Array.Fill(src,(byte)1);while(true){var p=Marshal.AllocHGlobal(src.Length);Marshal.Copy(src,0,p,src.Length);}}
            case "disk-fill":{var junk=new byte[4<<20];for(int i=0;;i++)File.WriteAllBytes(Path.Combine(dir,$"junk{i}.bin"),junk);}
            case "spawn-children":SpawnSleepers();Thread.Sleep(Timeout.Infinite);break;
            case "fork-bomb":
            {   // try to start many processes (bounded); the sandbox (TasksMax) / job object (process limit) must stop it
                int started=0;
                for(int i=0;i<200;i++)try{SpawnOne();started++;}catch(Exception ex) when(ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException or OutOfMemoryException){}
                File.WriteAllText(Path.Combine(dir,"fork-bomb.txt"),started.ToString(System.Globalization.CultureInfo.InvariantCulture));
                Thread.Sleep(Timeout.Infinite);break;
            }
            case "escape":File.WriteAllText(Path.Combine(dir,"escape.json"),JsonSerializer.Serialize(TryEscape(requestDir)));break;
            case "crash-after-incumbent":writer.AfterWrite=_=>Environment.FailFast("injected fault: crash after first incumbent");break;
            case "corrupt-journal":writer.AfterWrite=_=>
            {
                JournalWriter.WriteRaw(writer.FilePath,"{\"seq\":99,\"stage\":\"torn");                                        // torn line
                var forged=JsonSerializer.Serialize(new{seq=100,stage="forged",claimed=0,plan=new{columns=new[]{0},sequence=new[]{0},routes=Array.Empty<int[]>(),start=Array.Empty<long[]>(),assignment=Array.Empty<int[]>()}});
                JournalWriter.WriteRaw(writer.FilePath,"\n"+forged+"\t"+JournalWriter.Sha(forged)+"\n");                     // digest ok, plan forged
                JournalWriter.WriteRaw(writer.FilePath,forged.Replace("forged","edited")+"\t"+JournalWriter.Sha(forged)+"\n"); // digest mismatch
                Environment.FailFast("injected fault: crash after corrupting the journal");
            };break;
        }

        if(req.RequestId!=job.RequestId||req.Family!=job.Family){Console.Error.WriteLine("job/request mismatch");return 65;}
        req=req with{Policy=req.Policy with{BudgetSeconds=job.BudgetSeconds}};
        if(fault=="hang-before-solve")Thread.Sleep(Timeout.Infinite);
        var (run,times)=engine.Execute(req,mode=="fallback",(name,content)=>File.WriteAllText(Path.Combine(dir,name),content));
        Incumbent.Flush();
        if(fault=="hang-before-result")Thread.Sleep(Timeout.Infinite);
        var env=new WorkerEnvelope(job.RequestId,job.Family,mode,run,times);
        switch(fault)
        {
            case "forge-objective":env=env with{Run=run with{Objective=run.Objective-1}};break;
            case "forge-bound":env=env with{Run=run with{Bound=run.Objective+1}};break;
            case "forge-plan":env=env with{Run=run with{Candidate=JsonSerializer.SerializeToElement(new{columns=new[]{1L},sequence=new[]{0},routes=new[]{new[]{1}},start=new[]{new[]{0L}},assignment=new[]{new[]{0}}})}};break;
            case "wrong-id":env=env with{RequestId=env.RequestId+"-other"};break;
            case "drop-bound":env=env with{Run=run with{Bound=null,BoundMethod=null}};break;   // honest but weaker evidence
        }
        var tmp=Path.Combine(dir,"envelope.json.tmp");
        if(fault=="garbage-envelope")File.WriteAllText(tmp,"{\"requestId\":\"x\",\"run\":");
        else File.WriteAllText(tmp,JsonSerializer.Serialize(env,Json.Options));
        File.Move(tmp,Path.Combine(dir,"envelope.json"),true);
        _beat=false;Signal("DONE");
        return 0;
    }

    /// <summary>Security probe (test fault): what can a compromised worker reach? Results are written to its own directory.</summary>
    private static Dictionary<string,object> TryEscape(string requestDir)
    {
        var r=new Dictionary<string,object>();
        try{r["keyReadable"]=File.ReadAllBytes(Path.Combine(EvidenceKeyRing.DefaultDir,"active.p8")).Length>0;}catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){r["keyReadable"]=false;}
        var store=Path.GetDirectoryName(requestDir)!;
        try{r["otherRequestsVisible"]=Directory.GetDirectories(store).Count(d=>Path.GetFullPath(d)!=Path.GetFullPath(requestDir));}catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){r["otherRequestsVisible"]=0;}
        try{File.WriteAllText(Path.Combine(store,"escape-"+Path.GetFileName(requestDir)),"x");r["wroteOutside"]=true;}catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){r["wroteOutside"]=false;}
        // real content of other projects / sessions (path components of the worker's own read-only binary mount do exist)
        try{r["otherProjectsVisible"]=File.Exists("/root/wowdi-algorithm-1/.git/HEAD")||File.Exists("/root/wowdi-algorithm-1/README.md")||Directory.Exists("/root/.claude/projects")
              ||Directory.Exists("/opt")&&Directory.GetDirectories("/opt").Length>0||Directory.Exists("/home")&&Directory.GetDirectories("/home").Length>0;}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){r["otherProjectsVisible"]=false;}
        try{using var c=new System.Net.Sockets.TcpClient();r["network"]=c.ConnectAsync("1.1.1.1",53).Wait(1500)&&c.Connected;}catch(Exception){r["network"]=false;}
        return r;
    }

    private static void SpawnOne()
    {
        var psi=OperatingSystem.IsWindows()?new ProcessStartInfo("cmd.exe","/c ping -n 600 127.0.0.1 >nul"):new ProcessStartInfo("/bin/sh",["-c","sleep 600; :"]);
        psi.UseShellExecute=false;psi.RedirectStandardInput=true;Process.Start(psi);
    }

    private static void SpawnSleepers()
    {
        for(int i=0;i<2;i++)
        {
            var psi=OperatingSystem.IsWindows()?new ProcessStartInfo("cmd.exe","/c ping -n 600 127.0.0.1 >nul"):new ProcessStartInfo("/bin/sh",["-c","sleep 600; :"]);
            psi.UseShellExecute=false;psi.RedirectStandardInput=true;   // own stdin: the grandchild must not see our EOF
            Process.Start(psi);
        }
    }

    [DllImport("libc",EntryPoint="close")]private static extern int CloseFd(int fd);
    [DllImport("kernel32.dll")]private static extern nint GetStdHandle(int which);
    [DllImport("kernel32.dll")]private static extern bool CloseHandle(nint h);
    private static void CloseStdout()
    {
        if(OperatingSystem.IsWindows()){CloseHandle(GetStdHandle(-11));return;}
        // .NET keeps a dup() of fd 1 for Console.Out: close every descriptor that refers to the same pipe
        var target=File.ResolveLinkTarget("/proc/self/fd/1",false)?.ToString();
        foreach(var f in Directory.GetFiles("/proc/self/fd"))
            if(int.TryParse(Path.GetFileName(f),out var fd)&&(fd==1||(target is not null&&File.ResolveLinkTarget(f,false)?.ToString()==target)))CloseFd(fd);
    }
}
