using System.CommandLine;
using System.Text;
using System.Text.Json;
using WowDi.IndustrialPlanning;
using WowDi.Uadie.Factory.Verification;
namespace WowDi.Cli;

internal static class LinkedSnapshotCommands
{
    internal static void Register(Command study,CommandOptions shared,TextWriter output,TextWriter error)
    {
        foreach(bool save in new[]{true,false})
        {
            string name=save?"linked-verifier-save":"linked-verifier-replay";
            var command=new Command(name,save?"Capture a verified linked prefix snapshot.":"Revalidate an untrusted saved prefix and replay a revised certificate.");
            var source=new Argument<string>("source");
            var evidence=new Option<string>("--evidence"){Required=true};
            var snapshot=new Option<string>("--snapshot"){Required=true};
            var tenant=new Option<string>("--trusted-tenant"){Required=true};
            var prefix=new Option<int>("--prefix-groups"){Required=true};
            var baseline=new Option<string>("--baseline"){Required=!save};
            var seconds=new Option<int>("--seconds"){DefaultValueFactory=_=>30};
            command.Arguments.Add(source);
            foreach(var o in new Option[]{evidence,snapshot,tenant,prefix,seconds})command.Options.Add(o);
            if(!save)command.Options.Add(baseline);
            study.Subcommands.Add(command);
            command.SetAction((args,ct)=>{
                var writer=new CliOutput(output,error,shared.Read(args));
                Task<int> Report(string status,object details,int code=0)
                {string json=Encoding.UTF8.GetString(StudyWire.Encode(details));writer.WriteResult("study "+name,new Dictionary<string,string?>{{"status",status},{"details",json}},status+Environment.NewLine+json);return Task.FromResult(code);}
                int limit=args.GetValue(seconds);
                if(limit is <1 or >120)return Report("Rejected",new{reason="Invalid deadline."},2);
                using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(limit));
                using var linked=CancellationTokenSource.CreateLinkedTokenSource(ct,deadline.Token);
                try
                {
                    const int max=16*1024*1024;
                    IndustrialStudy Read(string p)=>IndustrialStudy.Read(FactoryWire.ReadBounded(p,max));
                    var s=Read(args.GetValue(source)!);
                    var proof=StudyWire.Decode<StudyEvidence>(FactoryWire.ReadBounded(args.GetValue(evidence)!,max));
                    string path=args.GetValue(snapshot)!;
                    string trusted=args.GetValue(tenant)!;
                    int count=args.GetValue(prefix);
                    if(save)
                    {
                        var bytes=VerifiedLinkedSnapshot.Capture(s,proof,trusted,count,linked.Token);
                        StudyWire.SaveNew(path,bytes,linked.Token);
                        return Report("Captured",new{snapshotBytes=bytes.Length,sourceSha256=s.SourceSha256,prefixGroups=count});
                    }
                    var r=VerifiedLinkedSnapshot.RestoreReplay(Read(args.GetValue(baseline)!),s,proof,
                        FactoryWire.ReadBounded(path,VerifiedLinkedSnapshot.MaximumBytes),trusted,count,linked.Token);
                    return Report(r.Replay.Verdict.Status,r);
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
