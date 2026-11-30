using System.Text.Json;
using WowDi.Contracts;
using WowDi.Runtime.Governance;
using WowDi.Uadie.Factory.Adapter;
using WowDi.Uadie.Factory.Verification;
using WowDi.Verification.Bounds;
if(args.Length>0&&args[0].StartsWith("industrial-",StringComparison.Ordinal))return IndustrialWorker.Run(args);
FactoryWorkerReply reply;
try
{
    if(!((args.Length==4&&args[0] is "solve" or "verify")||(args.Length==7&&args[0]=="repair")))throw new ContractException("worker.arguments","Invalid invocation.");
    var raw=FactoryWire.ReadBounded(args[1],1024*1024);
    var scope=FactoryProfile.Scope(raw,args[2]);
    if(args[0]=="solve")
    {
        var proof=FactoryAdapter.Solve(raw,scope,new WorkerBudget(1,768*1024*1024,TimeSpan.FromSeconds(30)));
        reply=new("Completed",null,proof,null);
    }
    else if(args[0]=="repair")
    {
        var old=FactoryWire.ReadBounded(args[4],1024*1024);
        var previousScope=FactoryProfile.Scope(old,args[5]);
        var result=FactoryRevisionAdapter.Revise(raw,scope,new WorkerBudget(1,768*1024*1024,TimeSpan.FromSeconds(30)),old,previousScope,FactoryWire.ReadBounded(args[6],FactoryProfile.MaxProofBytes));
        reply=new("Completed",null,result.Proof,null,result.Mode,result.ReusedProducts,result.ReoptimizedProducts);
    }
    else
    {
        var proof=FactoryWire.ReadBounded(args[3],FactoryProfile.MaxProofBytes);
        var verified=EvidenceClassifier.AssessFactory(raw,scope,proof);
        reply=new("Completed",null,null,verified);
    }
}
catch(ContractException e){reply=new("Rejected",e.Code,null,null);}
catch(NotSupportedException){reply=new("Unsupported","factory.budgetOrProfile",null,null);}
catch(Exception e)when(e is JsonException or ArgumentException or FormatException or InvalidOperationException or OverflowException or DivideByZeroException or KeyNotFoundException)
{reply=new("Rejected","factory.invalidProofOrModel",null,null);}
catch(Exception e)when(e is IOException or UnauthorizedAccessException){reply=new("Failed","factory.io",null,null);}
Console.WriteLine(JsonSerializer.Serialize(reply,FactoryWire.Options));
return 0;
