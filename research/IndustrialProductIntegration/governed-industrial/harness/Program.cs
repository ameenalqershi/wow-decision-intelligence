using System.Diagnostics;
using System.Text;
using WowDi.IndustrialPlanning;
using WowDi.Runtime.Governance;
using WowDi.Solver.Contracts;
string Env(string key)=>Environment.GetEnvironmentVariable("WOWDI_UADIE_"+key)??throw new InvalidOperationException(key);
var deployment=new IndustrialDeployment(true,Env("DOTNET"),Env("BOOTSTRAP"),Env("WORKER"),Env("CGROUP"));
if(args.Length!=3||args[2] is not ("solve" or "verify"))return 2;
var stage=args[2];var source=StudyWire.ReadFile(args[0]);var dest=args[1];using var cancel=new CancellationTokenSource();
var task=new GovernedStudy(deployment).ExecuteAsync(source,dest,"demo","cancel-"+stage,"min-cost",
    new(1,256L*1024*1024,TimeSpan.FromSeconds(30)),false,cancel.Token);
var watch=Stopwatch.StartNew();int? pid=null;
while(!task.IsCompleted&&watch.Elapsed<TimeSpan.FromSeconds(15))
{
    foreach(var scope in Directory.EnumerateDirectories(deployment.CgroupRoot,"wowdi-*"))
    {
        try
        {
            foreach(string p in File.ReadAllLines(Path.Combine(scope,"cgroup.procs")))
            {
                if(!int.TryParse(p,out int id))continue;
                var cmd=Encoding.UTF8.GetString(File.ReadAllBytes("/proc/"+id+"/cmdline")).Split('\0',StringSplitOptions.RemoveEmptyEntries);
                if(cmd.Length>=3&&cmd[1]==deployment.Worker&&cmd[2]=="industrial-"+stage){pid=id;cancel.Cancel();break;}
            }
        }
        catch(IOException){}catch(UnauthorizedAccessException){}
        if(pid is not null)break;
    }
    if(pid is not null)break;
    await Task.Delay(2);
}
var result=await task;
bool gone=pid is not null&&!Directory.Exists("/proc/"+pid.Value);
bool empty=!Directory.EnumerateDirectories(deployment.CgroupRoot,"wowdi-*").Any();
Console.WriteLine(System.Text.Encoding.UTF8.GetString(StudyWire.Encode(new{stage,observed=pid is not null,gone,empty,result,exists=File.Exists(dest)})));
return pid is not null&&gone&&empty&&result.Termination==Termination.Cancelled&&result.CleanupConfirmed&&!result.Saved&&result.Result is null&&!File.Exists(dest)?0:1;
