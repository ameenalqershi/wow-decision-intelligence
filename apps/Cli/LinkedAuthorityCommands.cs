using System.CommandLine;
using System.Text;
using System.Text.Json;
using WowDi.IndustrialPlanning;
using WowDi.Uadie.Factory.Verification;
namespace WowDi.Cli;

internal static class LinkedAuthorityCommands
{
    internal static void Register(Command study,CommandOptions shared,TextWriter output,TextWriter error)
    {
        var command=new Command("linked-authorized-replay","Replay against the current host-pinned revision authority.");
        var source=new Argument<string>("source");
        var evidence=new Option<string>("--evidence"){Required=true};
        var snapshot=new Option<string>("--snapshot"){Required=true};
        var tenant=new Option<string>("--trusted-tenant"){Required=true};
        var baseline=new Option<string>("--baseline"){Required=true};
        var authority=new Option<string>("--authority"){Required=true};
        var pin=new Option<string>("--current-authority-sha256"){Required=true,Description="Current digest from an independent trusted host, never from the cache."};
        var seconds=new Option<int>("--seconds"){DefaultValueFactory=_=>30};
        command.Arguments.Add(source);
        foreach(var o in new Option[]{evidence,snapshot,tenant,baseline,authority,pin,seconds})command.Options.Add(o);
        study.Subcommands.Add(command);
        command.SetAction((args,ct)=>{
            var writer=new CliOutput(output,error,shared.Read(args));
            Task<int> Report(string status,object details,int code=0)
            {string json=Encoding.UTF8.GetString(StudyWire.Encode(details));writer.WriteResult("study linked-authorized-replay",new Dictionary<string,string?>{{"status",status},{"details",json}},status+Environment.NewLine+json);return Task.FromResult(code);}
            int limit=args.GetValue(seconds);
            if(limit is <1 or >120)return Report("Rejected",new{reason="Invalid deadline."},2);
            using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(limit));
            using var linked=CancellationTokenSource.CreateLinkedTokenSource(ct,deadline.Token);
            try
            {
                const int max=16*1024*1024;
                IndustrialStudy Read(string path)=>IndustrialStudy.Read(FactoryWire.ReadBounded(path,max));
                var r=LinkedRevisionReplay.Replay(Read(args.GetValue(baseline)!),Read(args.GetValue(source)!),
                    StudyWire.Decode<StudyEvidence>(FactoryWire.ReadBounded(args.GetValue(evidence)!,max)),
                    FactoryWire.ReadBounded(args.GetValue(snapshot)!,VerifiedLinkedSnapshot.MaximumBytes),
                    FactoryWire.ReadBounded(args.GetValue(authority)!,LinkedRevisionReplay.MaximumAuthorityBytes),
                    args.GetValue(tenant)!,args.GetValue(pin)!,linked.Token);
                return Report(r.Result.Replay.Verdict.Status,r);
            }
            catch(OperationCanceledException){return Report("Unknown",new{termination=ct.IsCancellationRequested?"Cancelled":"Timeout"},ct.IsCancellationRequested?(int)CliExitCode.Cancelled:5);}
            catch(NotSupportedException e){return Report("Unknown",new{reason=e.Message},3);}
            catch(Exception e)when(e is StudyException or JsonException or FormatException or ArithmeticException or ArgumentException)
            {return Report("Rejected",new{reason=e.Message},4);}
            catch(Exception e)when(e is IOException or UnauthorizedAccessException){return Report("Failed",new{reason="Input unavailable."},5);}
        });
    }
}
