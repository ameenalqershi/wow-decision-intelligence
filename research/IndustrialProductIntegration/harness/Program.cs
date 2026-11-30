using System.Diagnostics;
using System.Text;
using System.Text.Json;
using WowDi.Runtime.Governance;
using WowDi.Solver.Contracts;
using WowDi.Uadie.Factory.Adapter;
using WowDi.Uadie.Factory.Runtime;
using WowDi.Uadie.Factory.Verification;
using WowDi.Verification.Bounds;
var budget=new WorkerBudget(1,256*1024*1024,TimeSpan.FromSeconds(30));
void Need(bool ok,string why){if(!ok)throw new InvalidOperationException(why);}
if(args is ["regression",var folder])
{
    int ok=0,optimal=0,infeasible=0;var sw=Stopwatch.StartNew();
    using var manifest=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(folder,"manifest.json")));
    foreach(var entry in manifest.RootElement.EnumerateArray())
    {
        string name=entry.GetProperty("name").GetString()!,expected=entry.GetProperty("status").GetString()!;
        var raw=File.ReadAllBytes(Path.Combine(folder,name));
        var scope=FactoryProfile.Scope(raw,"r"+ok);
        var proof=FactoryAdapter.Solve(raw,scope,budget);
        var result=EvidenceClassifier.AssessFactory(raw,scope,proof);
        Need(result.Status.ToString()==expected,"status "+name);
        Need(result.Objective==entry.GetProperty("objective").GetString(),"objective "+name);
        Need(result.Bound==result.Objective,"gap "+name);
        if(result.Status==MathematicalStatus.Optimal)optimal++;else infeasible++;
        ok++;
    }
    Console.WriteLine(JsonSerializer.Serialize(new{ok,optimal,infeasible,elapsedMs=sw.ElapsedMilliseconds,peakBytes=Process.GetCurrentProcess().PeakWorkingSet64}));return 0;
}
if(args is ["cancel",var source,var dest,var stage])
{
    string Env(string n)=>Environment.GetEnvironmentVariable("WOWDI_UADIE_"+n)??throw new InvalidOperationException(n);
    var deployment=new FactoryDeployment(true,Env("DOTNET"),Env("BOOTSTRAP"),Env("WORKER"),Env("CGROUP"));
    using var cts=new CancellationTokenSource();
    var task=new FactoryRuntime(deployment).SolveAsync(source,dest,"cancel-"+stage,budget,false,cts.Token);
    bool observed=false;int? pid=null;var sw=Stopwatch.StartNew();
    while(!task.IsCompleted&&sw.Elapsed<TimeSpan.FromSeconds(15))
    {
        foreach(var scope in Directory.EnumerateDirectories(deployment.CgroupRoot,"wowdi-*"))
        {
            try
            {
                foreach(string line in File.ReadAllLines(Path.Combine(scope,"cgroup.procs")))
                {
                    if(!int.TryParse(line,out int p))continue;
                    string[] command=Encoding.UTF8.GetString(File.ReadAllBytes("/proc/"+p+"/cmdline")).Split('\0',StringSplitOptions.RemoveEmptyEntries);
                    if(command.Length>=3&&command[1]==deployment.Worker&&command[2]==stage)
                    {observed=true;pid=p;cts.Cancel();break;}
                }
            }
            catch(IOException){}catch(UnauthorizedAccessException){}
            if(observed)break;
        }
        if(observed)break;await Task.Delay(2);
    }
    var result=await task;
    bool scopesGone=!Directory.EnumerateDirectories(deployment.CgroupRoot,"wowdi-*").Any();
    bool pidGone=pid.HasValue&&!Directory.Exists("/proc/"+pid.Value);
    Console.WriteLine(JsonSerializer.Serialize(new{stage,observed,pidGone,scopesGone,result.Termination,result.Status,result.CleanupConfirmed,result.Saved,result.WorkersStarted,result.ElapsedMs,exists=File.Exists(dest)},FactoryWire.Options));
    Need(observed&&pidGone&&scopesGone&&result.Termination==Termination.Cancelled&&result.CleanupConfirmed&&!result.Saved&&result.Verification is null&&!File.Exists(dest),"cancellation qualification");
    return 0;
}
if(args is ["tamper",var tamperSource, var fixtureDir])
{
    var raw=File.ReadAllBytes(tamperSource);var original=FactoryProfile.Scope(raw,"tamper");
    var proof=FactoryAdapter.Solve(raw,original,budget);int rejected=0;
    foreach(string name in new[]{"changed","direction","unit","precision"})
    {
        var next=File.ReadAllBytes(Path.Combine(fixtureDir,name+".udir.json"));
        var scope=FactoryProfile.Scope(next,"tamper");
        var altered=System.Text.Json.Nodes.JsonNode.Parse(proof)!;
        altered["scope"]=JsonSerializer.SerializeToNode(scope,FactoryWire.Options);
        bool refused=false;
        try{_=EvidenceClassifier.AssessFactory(next,scope,JsonSerializer.SerializeToUtf8Bytes(altered,FactoryWire.Options));}
        catch(Exception e)when(e is WowDi.Contracts.ContractException or ArgumentException or InvalidOperationException or JsonException or NotSupportedException){refused=true;Console.WriteLine(name+" rejected: "+e.Message);}
        Need(refused,"rebinding accepted "+name);rejected++;
    }
    Console.WriteLine(JsonSerializer.Serialize(new{rejected}));return 0;
}
if(args.Length>0&&args[0] is "import-source" or "verify-source")
{
    try
    {
        if(args.Length!=3)return 2;
        var raw=FactoryWire.ReadBounded(args[1],FactorySourceAdmission.MaximumBytes);
        if(args[0]=="import-source")
        {
            var compiled=FactorySourceImport.Compile(raw);
            using var output=new FileStream(args[2],FileMode.CreateNew);output.Write(compiled);
            Console.WriteLine(JsonSerializer.Serialize(new{source=FactoryProfile.Hash(raw),udir=FactoryProfile.Hash(compiled),verified=true}));return 0;
        }
        FactorySourceAdmission.VerifyMapping(raw,FactoryWire.ReadBounded(args[2],1024*1024));
        Console.WriteLine("{\"mappingVerified\":true}");return 0;
    }
    catch(Exception e)when(e is WowDi.Contracts.ContractException or JsonException or ArgumentException or InvalidOperationException or NotSupportedException or FormatException or OverflowException or IOException)
    {
        Console.WriteLine(JsonSerializer.Serialize(new{status="Rejected",diagnostic=e is WowDi.Contracts.ContractException c?c.Code:"factory.source.invalid"}));return 2;
    }
}
return 2;
