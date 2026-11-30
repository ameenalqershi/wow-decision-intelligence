using System.CommandLine;
using System.Text;
using System.Text.Json;
using WowDi.IndustrialPlanning;
using WowDi.JointPlanning;
namespace WowDi.Cli;
internal static class JointPolicyCommands
{
    internal static void Register(Command study,CommandOptions shared,TextWriter output,TextWriter error)
    {
        foreach(bool verify in new[]{false,true})
        {
            var name=verify?"policy-verify":"policy-solve";
            var command=new Command(name,"Bounded nonanticipative batch selection and scenario recourse.");
            var source=new Argument<string>("source");var evidence=new Option<string>("--evidence"){Required=true};
            var seconds=new Option<int>("--seconds"){DefaultValueFactory=_=>30};
            command.Arguments.Add(source);command.Options.Add(evidence);command.Options.Add(seconds);study.Subcommands.Add(command);
            command.SetAction((args,ct)=>{
                var writer=new CliOutput(output,error,shared.Read(args));
                Task<int> Report(string status,object details,int code=0)
                {string json=Encoding.UTF8.GetString(StudyWire.Encode(details));writer.WriteResult("study "+name,new Dictionary<string,string?>{{"status",status},{"details",json}},status+Environment.NewLine+json);return Task.FromResult(code);}
                int limit=args.GetValue(seconds);
                if(limit is <1 or >120)return Report("Rejected",new{reason="Invalid deadline."},2);
                using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(limit));using var linked=CancellationTokenSource.CreateLinkedTokenSource(ct,deadline.Token);
                try
                {
                    var raw=WowDi.Uadie.Factory.Verification.FactoryWire.ReadBounded(args.GetValue(source)!,1048576);
                    var model=JointPolicyModel.Read(raw);
                    if(verify)
                    {
                        var proof=StudyWire.Decode<JointPolicyProof>(WowDi.Uadie.Factory.Verification.FactoryWire.ReadBounded(args.GetValue(evidence)!,1048576));
                        var verdict=JointPolicyVerifier.Replay(model,proof,linked.Token);return Report(verdict.Status,verdict);
                    }
                    var result=JointPolicySolver.Solve(model,limit,linked.Token);
                    if(result.Evidence is null)return Report(result.Status,result,3);
                    var proofBytes=StudyWire.Encode(result.Evidence!);
                    if(proofBytes.Length>1048576)return Report("Unknown",new{reason="Joint proof exceeds transport limit."},3);
                    StudyWire.SaveNew(args.GetValue(evidence)!,proofBytes,linked.Token);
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
