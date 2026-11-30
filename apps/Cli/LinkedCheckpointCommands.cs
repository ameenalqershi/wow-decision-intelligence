using System.CommandLine;
using System.Text;
using System.Text.Json;
using WowDi.IndustrialPlanning;
using WowDi.Uadie.Factory.Verification;
namespace WowDi.Cli;

internal static class LinkedCheckpointCommands
{
    internal static void Register(Command study,CommandOptions shared,TextWriter output,TextWriter error)
    {
        foreach(bool save in new[]{true,false})
        {
            string name=save?"linked-cache-save":"linked-cache-solve";
            var command=new Command(name,save?"Save a bounded solver candidate checkpoint.":"Solve using a saved candidate, independently verify, and publish a new proof.");
            var source=new Argument<string>("source");var checkpoint=new Option<string>("--checkpoint"){Required=true};
            var evidence=new Option<string>("--evidence"){Required=true};var groups=new Option<int>("--suffix-groups"){Required=true};
            var seconds=new Option<int>("--seconds"){DefaultValueFactory=_=>30};
            command.Arguments.Add(source);command.Options.Add(checkpoint);command.Options.Add(seconds);
            if(save)command.Options.Add(groups);else command.Options.Add(evidence);
            study.Subcommands.Add(command);
            command.SetAction((args,ct)=>{
                var writer=new CliOutput(output,error,shared.Read(args));
                Task<int> Report(string status,object details,int code=0)
                {string json=Encoding.UTF8.GetString(StudyWire.Encode(details));writer.WriteResult("study "+name,new Dictionary<string,string?>{{"status",status},{"details",json}},status+Environment.NewLine+json);return Task.FromResult(code);}
                int limit=args.GetValue(seconds);
                if(limit is <1 or >120)return Report("Rejected",new{reason="Invalid deadline."},2);
                using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(limit));using var linked=CancellationTokenSource.CreateLinkedTokenSource(ct,deadline.Token);
                try
                {
                    var input=IndustrialStudy.Read(FactoryWire.ReadBounded(args.GetValue(source)!,16*1024*1024));
                    var path=args.GetValue(checkpoint)!;
                    if(save)
                    {
                        var memory=LinkedSolverMemory.Capture(input,args.GetValue(groups),linked.Token);
                        var raw=memory.Export(linked.Token);
                        StudyWire.SaveNew(path,raw,linked.Token);
                        return Report(memory.Baseline.Run.Status,new{checkpointBytes=raw.Length,baseline=memory.Baseline});
                    }
                    var result=LinkedSolverMemory.RestoreSolve(input,FactoryWire.ReadBounded(path,LinkedSolverMemory.MaximumCheckpointBytes),linked.Token);
                    StudyWire.SaveNew(args.GetValue(evidence)!,StudyWire.Encode(result.Resolve.Run.Evidence!),linked.Token);
                    return Report(result.Resolve.Run.Status,result);
                }
                catch(OperationCanceledException){return Report("Unknown",new{termination=ct.IsCancellationRequested?"Cancelled":"Timeout"},ct.IsCancellationRequested?(int)CliExitCode.Cancelled:5);}
                catch(NotSupportedException e){return Report("Unknown",new{reason=e.Message},3);}
                catch(Exception e)when(e is StudyException or JsonException or FormatException or ArithmeticException or ArgumentException)
                {return Report("Rejected",new{reason=e.Message},4);}
                catch(Exception e)when(e is IOException or UnauthorizedAccessException){return Report("Failed",new{reason="Input or output unavailable."},5);}
            });
        }
    }
}
