using System.CommandLine;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using WowDi.IndustrialPlanning;
using WowDi.Uadie.Factory.Verification;
using WowDi.Verification.Evidence;
namespace WowDi.Cli;

internal static class LinkedLedgerCommands
{
    internal static void Register(Command study,CommandOptions shared,TextWriter output,TextWriter error)
    {
        foreach(string mode in new[]{"init","advance","replay"})
        {
            string name="linked-ledger-"+mode;
            var cmd=new Command(name,"Host-owned local revision authority: "+mode);
            var database=new Option<string>("--database"){Required=true};
            cmd.Options.Add(database);
            var source=new Argument<string>("source");
            var baseline=new Option<string>("--baseline"){Required=true};
            var evidence=new Option<string>("--evidence"){Required=true};
            var snapshot=new Option<string>("--snapshot"){Required=true};
            var tenant=new Option<string>("--trusted-tenant"){Required=true};
            var head=new Option<string>("--expected-head"){Required=mode=="advance",Description="Host expected current digest, or genesis for first publication."};
            var prefix=new Option<int>("--prefix-groups"){Required=true};
            var seconds=new Option<int>("--seconds"){DefaultValueFactory=_=>30};
            if(mode!="init")
            {
                cmd.Arguments.Add(source);
                foreach(var o in new Option[]{baseline,evidence,snapshot,tenant,head,seconds})cmd.Options.Add(o);
                if(mode=="advance")cmd.Options.Add(prefix);
            }
            study.Subcommands.Add(cmd);
            cmd.SetAction((args,ct)=>{
                var writer=new CliOutput(output,error,shared.Read(args));
                Task<int> Report(string status,object details,int code=0)
                {string json=Encoding.UTF8.GetString(StudyWire.Encode(details));writer.WriteResult("study "+name,new Dictionary<string,string?>{{"status",status},{"details",json}},status+Environment.NewLine+json);return Task.FromResult(code);}
                int limit=mode=="init"?30:args.GetValue(seconds);
                if(limit is <1 or >120)return Report("Rejected",new{reason="Invalid deadline."},2);
                using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(limit));
                using var linked=CancellationTokenSource.CreateLinkedTokenSource(ct,deadline.Token);
                try
                {
                    linked.Token.ThrowIfCancellationRequested();
                    string path=args.GetValue(database)!;
                    if(mode=="init"){LinkedAuthorityLedger.Initialize(path);return Report("Initialized",new{status="Initialized"});}
                    const int max=16*1024*1024;
                    IndustrialStudy Read(string file)=>IndustrialStudy.Read(FactoryWire.ReadBounded(file,max));
                    var old=Read(args.GetValue(baseline)!);var next=Read(args.GetValue(source)!);
                    var proof=StudyWire.Decode<StudyEvidence>(FactoryWire.ReadBounded(args.GetValue(evidence)!,max));
                    var memory=FactoryWire.ReadBounded(args.GetValue(snapshot)!,VerifiedLinkedSnapshot.MaximumBytes);
                    var ledger=LinkedAuthorityLedger.OpenExisting(path);
                    string trusted=args.GetValue(tenant)!;
                    var r=mode=="advance"?ledger.Advance(trusted,args.GetValue(head)!,old,next,proof,memory,args.GetValue(prefix),linked.Token):
                        ledger.ReplayCurrent(trusted,old,next,proof,memory,args.GetValue(head),linked.Token);
                    return Report(r.Result.Replay.Verdict.Status,r);
                }
                catch(OperationCanceledException){return Report("Unknown",new{termination=ct.IsCancellationRequested?"Cancelled":"Timeout"},ct.IsCancellationRequested?(int)CliExitCode.Cancelled:5);}
                catch(NotSupportedException e){return Report("Unknown",new{reason=e.Message},3);}
                catch(Exception e)when(e is StudyException or JsonException or FormatException or ArithmeticException or ArgumentException)
                {return Report("Rejected",new{reason=e.Message},4);}
                catch(Exception e)when(e is IOException or UnauthorizedAccessException or SqliteException){return Report("Failed",new{reason="Authority store unavailable or already initialized."},5);}
            });
        }
    }
}
