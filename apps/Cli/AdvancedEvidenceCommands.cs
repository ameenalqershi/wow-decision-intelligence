using System.CommandLine;
using System.Text;
using System.Text.Json;
using WowDi.Contracts;
using WowDi.IndustrialPlanning;
using WowDi.Uadie.Factory.Verification;
using WowDi.Verification.Evidence;
namespace WowDi.Cli;
internal static class AdvancedEvidenceCommands
{
    internal static void Register(Command study,CommandOptions shared,TextWriter output,TextWriter error)
    {
        foreach(bool replay in new[]{false,true})
        {
            string name=replay?"replay-advanced":"archive-advanced";
            var command=new Command(name,"Verify and persist/replay a precise schedule, joint production or joint policy certificate.");
            var source=new Argument<string>("source");
            var profile=new Option<string>("--profile"){Required=true,Description="schedule, joint, policy, lex or pareto"};
            var db=new Option<string>("--database"){Required=true};var tenant=new Option<string>("--tenant"){Required=true};
            var run=new Option<string>("--run-id"){Required=true};var proof=new Option<string>("--evidence"){Required=true};
            var id=new Option<string>("--evidence-id"){Required=true};var seconds=new Option<int>("--seconds"){DefaultValueFactory=_=>30};
            command.Arguments.Add(source);
            foreach(var o in new Option[]{profile,db,tenant,run,seconds,replay?id:proof})command.Options.Add(o);
            study.Subcommands.Add(command);
            command.SetAction((args,ct)=>{
                var writer=new CliOutput(output,error,shared.Read(args));
                Task<int> Report(string status,object value,int code=0)
                {var json=Encoding.UTF8.GetString(StudyWire.Encode(value));writer.WriteResult("study "+name,new Dictionary<string,string?>{{"status",status},{"details",json}},status+Environment.NewLine+json);return Task.FromResult(code);}
                int timeout=args.GetValue(seconds);
                if(timeout is <1 or >120)return Report("Rejected",new{reason="Invalid deadline."},2);
                using var timer=new CancellationTokenSource(TimeSpan.FromSeconds(timeout));using var stop=CancellationTokenSource.CreateLinkedTokenSource(ct,timer.Token);
                try
                {
                    string p=args.GetValue(profile) switch{"schedule"=>IndustrialStudyEvidence.ScheduleProfile,"joint"=>IndustrialStudyEvidence.JointProfile,"policy"=>IndustrialStudyEvidence.PolicyProfile,"lex"=>IndustrialStudyEvidence.LexProfile,"pareto"=>IndustrialStudyEvidence.ParetoProfile,_=>throw new StudyException("Unknown advanced profile.")};
                    var raw=FactoryWire.ReadBounded(args.GetValue(source)!,IndustrialStudyEvidence.AdvancedInputLimit);
                    string trusted=args.GetValue(tenant)!,r=args.GetValue(run)!,path=args.GetValue(db)!;
                    var scope=IndustrialStudyEvidence.AdvancedIdentity(p,raw);
                    if(scope.TenantId!=trusted)throw new StudyException("Tenant scope mismatch.");
                    IndustrialStudyEvidence record;
                    if(replay)
                    {
                        if(!File.Exists(path))throw new StudyException("Evidence store not found.");
                        record=new SqliteIndustrialEvidenceStore(path).Find(trusted,new(trusted,scope.ModelId,scope.RevisionId,r,args.GetValue(id)!),raw,stop.Token)
                            ??throw new StudyException("Evidence not found.");
                        if(record.Manifest.Profile!=p)throw new StudyException("Evidence profile mismatch.");
                    }
                    else
                    {
                        record=IndustrialStudyEvidence.CaptureAdvanced(p,trusted,r,raw,FactoryWire.ReadBounded(args.GetValue(proof)!,IndustrialStudyEvidence.AdvancedInputLimit),stop.Token);
                        new SqliteIndustrialEvidenceStore(path).Save(trusted,record,stop.Token);
                    }
                    using var assessment=JsonDocument.Parse(record.Assessment.ToArray());
                    return Report(record.Verdict.Status,new{key=record.Key,record.Manifest,verdict=assessment.RootElement});
                }
                catch(OperationCanceledException){return Report("Unknown",new{termination=ct.IsCancellationRequested?"Cancelled":"Timeout"},ct.IsCancellationRequested?(int)CliExitCode.Cancelled:5);}
                catch(NotSupportedException e){return Report("Unknown",new{reason=e.Message},3);}
                catch(ContractException e){return Report("Rejected",new{reason=e.Code},4);}
                catch(Exception e)when(e is StudyException or JsonException or ArgumentException or ArithmeticException){return Report("Rejected",new{reason=e.Message},4);}
                catch(Exception e)when(e is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException){return Report("Failed",new{reason="Evidence store unavailable."},5);}
            });
        }
    }
}
