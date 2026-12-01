using System.Diagnostics;
using System.Text.Json;
using WowDi.IndustrialPlanning;
using WowDi.Runtime.Governance;
using WowDi.Solver.Contracts;

if(args.Length!=5)throw new ArgumentException("dotnet bootstrap worker cgroup source");
var deployment=new IndustrialDeployment(true,args[0],args[1],args[2],args[3]);
var engine=new GovernedStudy(deployment);
byte[] source=File.ReadAllBytes(args[4]);
var tmp=Directory.CreateTempSubdirectory("wowdi-runtime-audit-");
int failed=0;
WorkerBudget Budget(double seconds)=>new(1,256L*1024*1024,TimeSpan.FromSeconds(seconds));
bool Empty()=>!Directory.EnumerateDirectories(args[3],"wowdi-*").Any();
void Record(string name,GovernedStudyOutcome outcome,bool ok,double? cancelMs=null)
{
    Console.WriteLine(JsonSerializer.Serialize(new{name,pass=ok,cancelMs,outcome,emptyScope=Empty()},StudyWire.Json));
    if(!ok)failed++;
}
try
{
    string good=Path.Combine(tmp.FullName,"good.json");
    var solved=await engine.ExecuteAsync(source,good,"demo","audit-solve","min-cost",Budget(20),false);
    byte[] prior=File.Exists(good)?File.ReadAllBytes(good):[];
    Record("real-solve",solved,solved.Status=="ProvenOptimal"&&solved.Result?.Objective?.ToString()=="129"&&solved.Result?.LowerBound?.ToString()=="129"&&solved.Saved&&solved.WorkersStarted==2&&solved.CleanupConfirmed&&prior.Length>0&&Empty());
    var verify=await engine.ExecuteAsync(source,good,"demo","audit-verify","min-cost",Budget(20),true);
    Record("real-verify",verify,verify.Status=="ProvenOptimal"&&verify.Result?.Objective?.ToString()=="129"&&verify.WorkersStarted==1&&!verify.Saved&&verify.CleanupConfirmed&&File.Exists(good)&&prior.SequenceEqual(File.ReadAllBytes(good))&&Empty());
    var overwrite=await engine.ExecuteAsync(source,good,"demo","audit-overwrite","min-cost",Budget(20),false);
    Record("no-overwrite",overwrite,!overwrite.Saved&&overwrite.Status=="Unknown"&&overwrite.Termination==Termination.Failed&&overwrite.CleanupConfirmed&&File.Exists(good)&&prior.SequenceEqual(File.ReadAllBytes(good))&&Empty());
    var denied=await engine.ExecuteAsync(source,good,"other","audit-denied","min-cost",Budget(20),false);
    Record("tenant-fence",denied,denied.Status=="Rejected"&&!denied.Saved&&denied.WorkersStarted==0&&File.Exists(good)&&prior.SequenceEqual(File.ReadAllBytes(good))&&Empty());
    for(int i=0;i<3;i++)
    {
        string target=Path.Combine(tmp.FullName,$"cancel-{i}.json");
        using var cancel=new CancellationTokenSource();
        var running=engine.ExecuteAsync(source,target,"demo",$"audit-cancel-{i}","min-cost",Budget(20),false,cancel.Token);
        var observe=Stopwatch.StartNew();bool observed=false;
        while(!running.IsCompleted&&observe.Elapsed<TimeSpan.FromSeconds(5))
        {
            foreach(var group in Directory.EnumerateDirectories(args[3],"wowdi-*"))
            {
                try { if(File.ReadLines(Path.Combine(group,"cgroup.events")).Contains("populated 1"))observed=true; }
                catch(IOException) {}
            }
            if(observed)break;
            await Task.Delay(5);
        }
        var latency=Stopwatch.StartNew();cancel.Cancel();
        var result=await running;
        Record($"cancel-started-{i}",result,observed&&result.WorkersStarted>=1&&result.Status=="Unknown"&&result.Termination==Termination.Cancelled&&result.CleanupConfirmed&&!result.Saved&&!File.Exists(target)&&Empty()&&latency.Elapsed<TimeSpan.FromSeconds(12),latency.Elapsed.TotalMilliseconds);
    }
    for(int i=0;i<3;i++)
    {
        string target=Path.Combine(tmp.FullName,$"timeout-{i}.json");
        var result=await engine.ExecuteAsync(source,target,"demo",$"audit-timeout-{i}","min-cost",Budget(.15),false);
        Record($"deadline-{i}",result,result.Status=="Unknown"&&result.Termination==Termination.Timeout&&result.CleanupConfirmed&&!result.Saved&&!File.Exists(target)&&Empty()&&result.ElapsedMs<12000);
    }
    Console.WriteLine(JsonSerializer.Serialize(new{total=10,failed,passed=10-failed,temporaryFiles=tmp.GetFiles("*.tmp-*").Length}));
    return failed==0&&tmp.GetFiles("*.tmp-*").Length==0?0:1;
}
finally { tmp.Delete(true); }
