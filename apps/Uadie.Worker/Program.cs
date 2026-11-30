using System.Text.Json;
using WowDi.Contracts;
using WowDi.Runtime.Governance;
using WowDi.Uadie.Factory.Adapter;
using WowDi.Uadie.Factory.Verification;
using WowDi.Verification.Bounds;
FactoryWorkerReply reply;
try
{
    if(args.Length!=4||args[0] is not ("solve" or "verify"))throw new ContractException("worker.arguments","Invalid invocation.");
    var raw=FactoryWire.ReadBounded(args[1],1024*1024);
    var scope=FactoryProfile.Scope(raw,args[2]);
    if(args[0]=="solve")
    {
        var proof=FactoryAdapter.Solve(raw,scope,new WorkerBudget(1,768*1024*1024,TimeSpan.FromSeconds(30)));
        reply=new("Completed",null,proof,null);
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
