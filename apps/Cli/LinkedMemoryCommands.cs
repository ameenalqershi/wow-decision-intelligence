using System.CommandLine;
using System.Text;
using System.Text.Json;
using WowDi.IndustrialPlanning;
using WowDi.Uadie.Factory.Verification;
namespace WowDi.Cli;

internal static class LinkedMemoryCommands
{
    internal static void Register(Command study,CommandOptions shared,TextWriter output,TextWriter error)
    {
        var command=new Command("linked-replay","Verify a revised linked-capacity certificate using a locally verified prefix.");
        var source=new Argument<string>("source");
        var evidence=new Option<string>("--evidence"){Required=true};
        var baseline=new Option<string>("--baseline"){Required=true};
        var oldProof=new Option<string>("--baseline-evidence"){Required=true};
        var prefix=new Option<int>("--prefix-groups"){Required=true};
        var seconds=new Option<int>("--seconds"){DefaultValueFactory=_=>30};
        command.Arguments.Add(source);
        foreach(var o in new Option[]{evidence,baseline,oldProof,prefix,seconds})command.Options.Add(o);
        study.Subcommands.Add(command);
        command.SetAction((args,ct)=>{
            var writer=new CliOutput(output,error,shared.Read(args));
            Task<int> Report(string status,object details,int code=0)
            {string json=Encoding.UTF8.GetString(StudyWire.Encode(details));writer.WriteResult("study linked-replay",new Dictionary<string,string?>{{"status",status},{"details",json}},status+Environment.NewLine+json);return Task.FromResult(code);}
            int limit=args.GetValue(seconds);
            if(limit is <1 or >120)return Report("Rejected",new{reason="Invalid deadline."},2);
            using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(limit));
            using var linked=CancellationTokenSource.CreateLinkedTokenSource(ct,deadline.Token);
            try
            {
                const int max=16*1024*1024;
                IndustrialStudy Read(string path)=>IndustrialStudy.Read(FactoryWire.ReadBounded(path,max));
                StudyEvidence Proof(string path)=>StudyWire.Decode<StudyEvidence>(FactoryWire.ReadBounded(path,max));
                var memory=VerifiedLinkedMemory.Capture(Read(args.GetValue(baseline)!),Proof(args.GetValue(oldProof)!),args.GetValue(prefix),linked.Token);
                var r=memory.Replay(Read(args.GetValue(source)!),Proof(args.GetValue(evidence)!),linked.Token);
                return Report(r.Verdict.Status,new{baselineCheckedAssignments=memory.BaselineVerdict.CheckedAssignments,replay=r});
            }
            catch(OperationCanceledException){return Report("Unknown",new{termination=ct.IsCancellationRequested?"Cancelled":"Timeout"},ct.IsCancellationRequested?(int)CliExitCode.Cancelled:5);}
            catch(NotSupportedException e){return Report("Unknown",new{reason=e.Message},3);}
            catch(Exception e)when(e is StudyException or JsonException or FormatException or ArithmeticException or ArgumentException)
            {return Report("Rejected",new{reason=e.Message},4);}
            catch(Exception e)when(e is IOException or UnauthorizedAccessException){return Report("Failed",new{reason="Input unavailable."},5);}
        });
    }
}
