using System.CommandLine;
using System.Text;
using System.Text.Json;
using WowDi.IndustrialPlanning;
using WowDi.PreciseScheduling;
namespace WowDi.Cli;
internal static class PreciseScheduleCommands
{
    internal static void Register(Command study,CommandOptions shared,TextWriter output,TextWriter error)
    {
        foreach (string name in new[] { "schedule-solve", "schedule-verify", "schedule-import-erp" })
        {
            bool verify = name == "schedule-verify";
            bool import = name == "schedule-import-erp";
            var command=new Command(name,"Bounded exact finite-grid scheduling with independent source replay.");
            var source=new Argument<string>("source");var evidence=new Option<string>("--evidence"){Required=true};
            var seconds=new Option<int>("--seconds"){DefaultValueFactory=_=>30};
            var baseline=new Option<string?>("--baseline");var baselineEvidence=new Option<string?>("--baseline-evidence");
            var erp = new Option<bool>("--erp") { Description = "Read and bind the original ERP mapping and data files." };
            var baselineErp = new Option<bool>("--baseline-erp") { Description = "Read the baseline from its original ERP mapping." };
            var destination = new Option<string>("--output") { Required = true };
            if (!verify && !import)
            {
                command.Options.Add(baseline); command.Options.Add(baselineEvidence); command.Options.Add(baselineErp);
            }
            if (import) command.Options.Add(destination);
            else { command.Options.Add(evidence); command.Options.Add(erp); }
            command.Arguments.Add(source);command.Options.Add(seconds);study.Subcommands.Add(command);
            command.SetAction((args,ct)=>{
                var writer=new CliOutput(output,error,shared.Read(args));
                Task<int> Report(string status,object details,int code=0)
                {string json=Encoding.UTF8.GetString(StudyWire.Encode(details));writer.WriteResult("study "+name,new Dictionary<string,string?>{{"status",status},{"details",json}},status+Environment.NewLine+json);return Task.FromResult(code);}
                int limit=args.GetValue(seconds);
                if(limit is <1 or >120)return Report("Rejected",new{reason="Invalid deadline."},2);
                using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(limit));using var linked=CancellationTokenSource.CreateLinkedTokenSource(ct,deadline.Token);
                try
                {
                    byte[] SourceBytes(string path, bool mapped) => mapped ? ScheduleErpImport.Import(path, linked.Token)
                        : WowDi.Uadie.Factory.Verification.FactoryWire.ReadBounded(path, AdmittedSchedule.MaxSourceBytes);
                    var raw = SourceBytes(args.GetValue(source)!, import || args.GetValue(erp));
                    if (import)
                    {
                        StudyWire.SaveNew(args.GetValue(destination)!, raw, linked.Token);
                        return Report("Imported", new { sourceSha256 = StudyWire.Hash(raw) });
                    }
                    var model=AdmittedSchedule.Read(raw);
                    if(verify)
                    {
                        var proof=StudyWire.Decode<ScheduleProof>(WowDi.Uadie.Factory.Verification.FactoryWire.ReadBounded(args.GetValue(evidence)!,AdmittedSchedule.MaxSourceBytes));
                        var verdict=ScheduleVerifier.Replay(model,proof,linked.Token);return Report(verdict.Status,verdict);
                    }
                    var basePath=args.GetValue(baseline);var baseProofPath=args.GetValue(baselineEvidence);
                    if((basePath is null)!=(baseProofPath is null))throw new StudyException("Both baseline and baseline evidence are required.");
                    if (args.GetValue(baselineErp) && basePath is null) throw new StudyException("A baseline ERP manifest is required.");
                    ScheduleRun result;
                    if(basePath is null)result=ScheduleSolver.Solve(model,linked.Token);
                    else
                    {
                        var prior=AdmittedSchedule.Read(SourceBytes(basePath,args.GetValue(baselineErp)));
                        var priorProof=StudyWire.Decode<ScheduleProof>(WowDi.Uadie.Factory.Verification.FactoryWire.ReadBounded(baseProofPath!,AdmittedSchedule.MaxSourceBytes));
                        result=ScheduleSolver.Reoptimize(prior,priorProof,model,linked.Token);
                    }
                    StudyWire.SaveNew(args.GetValue(evidence)!,StudyWire.Encode(result.Evidence!),linked.Token);
                    return Report(result.Status,result);
                }
                catch(OperationCanceledException){return Report("Unknown",new{termination=ct.IsCancellationRequested?"Cancelled":"Timeout"},ct.IsCancellationRequested?(int)CliExitCode.Cancelled:5);}
                catch(NotSupportedException e){return Report("Unknown",new{reason=e.Message},3);}
                catch(Exception e)when(e is StudyException or JsonException or FormatException or ArithmeticException or ArgumentException)
                {return Report("Rejected",new{reason=e.Message},verify?4:2);}
                catch(Exception e)when(e is IOException or UnauthorizedAccessException){return Report("Failed",new{reason="Input or output unavailable."},5);}
            });
        }
    }
}
