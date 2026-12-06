using System.Diagnostics;
using System.Text.Json;
using WowDi.Research.Engine;
using Xunit;

namespace WowDi.Research.Engine.Tests;

/// <summary>Phase 9 least privilege: the supervisor runs as an ordinary user (nobody); only the isolation broker is root.
/// Linux + root + systemd only (otherwise the tests return early: Windows has no broker — see SECURITY-REVIEW.md).</summary>
[Collection("isolation")]
public sealed class BrokerTests:IDisposable
{
    private readonly string _root="/tmp/wowdi-broker-"+Guid.NewGuid().ToString("N")[..8];
    private static bool Usable=>OperatingSystem.IsLinux()&&Environment.IsPrivilegedProcess&&LinuxSandbox.Availability.Ok;
    private const uint Nobody=65534;
    public BrokerTests(){Directory.CreateDirectory(_root);}
    public void Dispose(){try{Directory.Delete(_root,true);}catch(IOException){}catch(UnauthorizedAccessException){}}
    private static void Chown(string path,uint uid){var p=Process.Start("chown",["-R",$"{uid}:{uid}",path])!;p.WaitForExit();}
    private BrokerConfig Cfg(bool faults=false)=>new([_root],[Nobody],WorkerLauncher.ForDll(Path.Combine(AppContext.BaseDirectory,"wowdi-engine.dll")).FileName,
        [Path.Combine(AppContext.BaseDirectory,"wowdi-engine.dll")],MaxMemoryMb:2048,MaxCores:2,AllowFaultInjection:faults);

    [Fact]
    public void The_broker_validates_everything_a_client_sends()
    {
        if(!Usable||!OperatingSystem.IsLinux())return;
        var b=new IsolationBroker(Path.Combine(_root,"x.sock"),Cfg());
        var dir=Path.Combine(_root,"req");Directory.CreateDirectory(Path.Combine(dir,"main"));File.WriteAllText(Path.Combine(dir,"request.json"),"{}");File.WriteAllText(Path.Combine(dir,"main","job.json"),"{}");
        Chown(dir,Nobody);
        IsolationBroker.Request L(string d,long mem=512,int cores=1,double deadline=10,bool faults=false)=>new("launch",d,"main",5,deadline,mem,cores,faults);
        Assert.Contains("outside the allowed roots",b.Handle(L("/etc"),Nobody).Error);
        Assert.Contains("outside the allowed roots",b.Handle(L(_root+"/../etc"),Nobody).Error);
        var link=Path.Combine(_root,"link");Directory.CreateSymbolicLink(link,dir);
        Assert.Contains("symbolic links",b.Handle(L(link),Nobody).Error);
        Assert.Contains("not owned by the caller",b.Handle(L(dir),1234).Error);          // somebody else's request directory
        Assert.Contains("memory",b.Handle(L(dir,mem:999_999),Nobody).Error);
        Assert.Contains("cores",b.Handle(L(dir,cores:64),Nobody).Error);
        Assert.Contains("budget/deadline",b.Handle(L(dir,deadline:99_999),Nobody).Error);
        Assert.Contains("fault injection",b.Handle(L(dir,faults:true),Nobody).Error);
        Assert.Contains("unknown unit",b.Handle(new("kill",Unit:"sshd"),Nobody).Error);        // only its own units
        Assert.Contains("unknown operation",b.Handle(new("shell",Unit:"x"),Nobody).Error);
    }

    [Fact]
    public async Task Callers_are_authenticated_by_kernel_peer_credentials()
    {
        if(!Usable||!OperatingSystem.IsLinux())return;
        var sock=Path.Combine(_root,"b.sock");using var cts=new CancellationTokenSource();
        var run=new IsolationBroker(sock,Cfg()).Run(cts.Token);
        for(int i=0;i<50&&!File.Exists(sock);i++)await Task.Delay(50);
        var r=IsolationBroker.Call(sock,new("status",Unit:"anything"));   // this test process is root, only nobody is allowed
        Assert.False(r.Ok);Assert.Contains("uid 0 is not allowed",r.Error);
        cts.Cancel();await run;
    }

    [Fact]
    public async Task An_unprivileged_supervisor_decides_through_the_broker_and_recovers_from_a_fault()
    {
        if(!Usable||!OperatingSystem.IsLinux())return;
        var sock=Path.Combine(_root,"run","broker.sock");var store=Path.Combine(_root,"store");var keys=Path.Combine(_root,"keys");
        Directory.CreateDirectory(Path.GetDirectoryName(sock)!);Directory.CreateDirectory(store);Directory.CreateDirectory(keys);
        Chown(_root,Nobody);
        using var cts=new CancellationTokenSource();var run=new IsolationBroker(sock,Cfg(faults:true)).Run(cts.Token);
        for(int i=0;i<50&&!File.Exists(sock);i++)await Task.Delay(50);
        foreach(var (id,fault) in new[]{("ok",(string?)null),("hang","hang-before-result")})
        {
            var reqFile=Path.Combine(_root,id+".json");File.WriteAllBytes(reqFile,Samples.Bytes(Samples.Make("jobshop",id,3,budget:4)));Chown(reqFile,Nobody);
            var dll=Path.Combine(AppContext.BaseDirectory,"wowdi-engine.dll");var host=WorkerLauncher.ForDll(dll).FileName;
            var psi=new ProcessStartInfo("systemd-run"){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true};
            foreach(var a in new[]{"--pipe","--wait","--collect","--quiet","-p",$"User={Nobody}","-p",$"Group={Nobody}","-p","TemporaryFileSystem=/root:ro",
                "-p",$"BindReadOnlyPaths={AppContext.BaseDirectory.TrimEnd('/')} {Path.GetDirectoryName(host)}","-p",$"BindPaths={_root}",
                "--setenv",$"DOTNET_ROOT={Path.GetDirectoryName(host)}","--setenv",$"WOWDI_BROKER_SOCKET={sock}","--setenv",$"WOWDI_EVIDENCE_KEYS={keys}","--setenv","HOME="+_root,
                host,dll,"supervise",store,reqFile})psi.ArgumentList.Add(a);
            if(fault is not null)psi.ArgumentList.Add(fault);
            using var p=Process.Start(psi)!;var outp=await p.StandardOutput.ReadToEndAsync();var err=await p.StandardError.ReadToEndAsync();await p.WaitForExitAsync();
            var json=JsonDocument.Parse(outp[outp.IndexOf('{')..]).RootElement;var res=json.GetProperty("result");
            Assert.True(res.GetProperty("verdict").GetString() is "exactFeasible" or "certifiedGap" or "provenOptimal",outp+err);
            Assert.Equal(Nobody,json.GetProperty("supervisorUid").GetUInt32());   // the supervisor really ran unprivileged
            var w=json.GetProperty("workers")[0];
            Assert.Equal(fault is null?"completed":"killed-stalled|killed-deadline".Split('|').Contains(w.GetProperty("outcome").GetString())?w.GetProperty("outcome").GetString():"?",w.GetProperty("outcome").GetString());
            Assert.Equal(0,w.GetProperty("leftoverProcesses").GetInt32());
            // the worker ran as nobody too: its journal belongs to uid 65534
            var owner=Process.Start(new ProcessStartInfo("stat",["-c","%u",Path.Combine(store,id,"main","journal.jsonl")]){RedirectStandardOutput=true})!;
            Assert.Equal("65534",(await owner.StandardOutput.ReadToEndAsync()).Trim());
            Assert.Contains("broker-sandbox",json.GetProperty("isolation").GetString());
        }
        cts.Cancel();await run;
    }

    [Fact]
    public void Strict_mode_refuses_instead_of_running_unisolated()
    {
        var store=Path.Combine(_root,"strict");
        using var s=new Supervisor(store,WorkerLauncher.ForDll(Path.Combine(AppContext.BaseDirectory,"wowdi-engine.dll")),new IsolationLimits(Sandbox:SandboxMode.Off,EvidenceKeyDir:Path.Combine(_root,"k")));
        var req=Samples.Make("flowshop","strict",1,budget:1);req=req with{Policy=req.Policy with{RequireIsolation=true}};
        var d=s.Decide(Samples.Bytes(req));
        Assert.Equal(Verdict.InputRejected,d.Result.Verdict);Assert.Empty(d.Workers);Assert.Contains("requires worker isolation",d.Result.Rejections[0]);
        var inproc=new StandaloneEngine(Path.Combine(_root,"inproc")).Decide(Samples.Bytes(req));
        Assert.Equal(Verdict.InputRejected,inproc.Verdict);Assert.Contains("in-process engine provides none",inproc.Rejections[0]);
    }
}
