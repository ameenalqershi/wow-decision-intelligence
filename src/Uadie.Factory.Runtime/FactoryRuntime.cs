using System.Collections.Immutable;
using System.Diagnostics;
using System.Text.Json;
using WowDi.Contracts;
using WowDi.Runtime.Governance;
using WowDi.Solver.Contracts;
using WowDi.Uadie.Factory.Adapter;
using WowDi.Uadie.Factory.Verification;
namespace WowDi.Uadie.Factory.Runtime;

// Host-provisioned local registry only, never taken from the model.
public sealed record FactoryDeployment(bool Enabled,string Dotnet,string Bootstrap,string Worker,string CgroupRoot);
public sealed record FactorySavedEvidence(string Contract,FactoryRunScope Scope,byte[] Proof,FactoryVerificationResult Verification);
public sealed record FactoryRevisionRequest(string Model,string Evidence,string RunId);
public sealed record FactoryOutcome(string Status,Termination Termination,string? Diagnostic,FactoryRunScope? Scope,
    FactoryVerificationResult? Verification,long ElapsedMs,long? WorkerPeakBytes,long HostPeakBytes,bool CleanupConfirmed,bool Saved,int WorkersStarted,string? RevisionMode=null,int? ReusedProducts=null,int? ReoptimizedProducts=null);
public sealed class FactoryRuntime(FactoryDeployment deployment)
{
    public const string EvidenceContract="wowdi.uadie.factory.evidence/1";
    private const int InputLimit=1024*1024;
    public async Task<FactoryOutcome> SolveAsync(string source,string destination,string run,WorkerBudget budget,bool dryRun,CancellationToken ct=default,FactoryRevisionRequest? revision=null)
        =>await Execute(source,destination,run,budget,dryRun,false,ct,revision:revision);
    public async Task<FactoryOutcome> VerifyAsync(string source,string evidence,string run,WorkerBudget budget,CancellationToken ct=default)
        =>await Execute(source,evidence,run,budget,false,true,ct);
    public async Task<FactoryOutcome> ExportAsync(string source,string evidence,string destination,string run,WorkerBudget budget,CancellationToken ct=default)
        =>await Execute(source,evidence,run,budget,false,true,ct,destination);
    private async Task<FactoryOutcome> Execute(string source,string destination,string run,WorkerBudget budget,bool dryRun,bool verifyOnly,CancellationToken ct,string? exportDestination=null,FactoryRevisionRequest? revision=null)
    {
        var watch=Stopwatch.StartNew();FactoryRunScope? scope=null;long? peak=null;bool clean=true;int started=0;string? temp=null;string? revisionMode=null;int? reused=null,reoptimized=null;
        FactoryOutcome Outcome(string status,Termination term,string? code,FactoryVerificationResult? result=null,bool saved=false)
            =>new(status,term,code,scope,result,watch.ElapsedMilliseconds,peak,Process.GetCurrentProcess().PeakWorkingSet64,clean,saved,started,revisionMode,reused,reoptimized);
        if(!deployment.Enabled)return Outcome("Unsupported",Termination.Completed,"plan.optIn");
        if(budget.Threads!=1||budget.MemoryBytes<64*1024*1024||budget.MemoryBytes>768*1024*1024||budget.Deadline<=TimeSpan.Zero||budget.Deadline>TimeSpan.FromSeconds(120))
            return Outcome("Rejected",Termination.Completed,"factory.budget");
        using var deadline=new CancellationTokenSource(budget.Deadline);
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(ct,deadline.Token);
        CancellationToken token=stop.Token;
        try
        {
            token.ThrowIfCancellationRequested();
            byte[] raw=FactoryWire.ReadBounded(source,InputLimit);scope=FactoryProfile.Scope(raw,run);
            if(!verifyOnly)FactoryAdapter.ValidatePlan(raw,budget,true,token);
            if(dryRun)return Outcome("Planned",Termination.Completed,null);
            if(!OperatingSystem.IsLinux()||!File.Exists(deployment.Dotnet)||!File.Exists(deployment.Bootstrap)||!File.Exists(deployment.Worker)||string.IsNullOrWhiteSpace(deployment.CgroupRoot))
                return Outcome("Unsupported",Termination.Completed,"worker.deployment");
            temp=Directory.CreateTempSubdirectory("wowdi-factory-").FullName;
            string frozen=Path.Combine(temp,"original.udir.json"),proofPath=Path.Combine(temp,"proof.json");
            await File.WriteAllBytesAsync(frozen,raw,token);
            string previousSource=Path.Combine(temp,"previous.udir.json"),previousProof=Path.Combine(temp,"previous.proof.json");
            if(revision is not null)
            {
                var oldRaw=FactoryWire.ReadBounded(revision.Model,InputLimit);
                var oldScope=FactoryProfile.Scope(oldRaw,revision.RunId);
                var oldEvidence=JsonSerializer.Deserialize<FactorySavedEvidence>(FactoryWire.ReadBounded(revision.Evidence,512*1024),FactoryWire.Options);
                if(oldEvidence is null||oldEvidence.Contract!=EvidenceContract||oldEvidence.Scope!=oldScope||oldEvidence.Proof is null||oldEvidence.Proof.Length is <1 or >FactoryProfile.MaxProofBytes)
                    return Outcome("Rejected",Termination.Completed,"factory.priorEvidenceScope");
                await File.WriteAllBytesAsync(previousSource,oldRaw,token);
                await File.WriteAllBytesAsync(previousProof,oldEvidence.Proof,token);
            }
            var gov=new WorkerGovernor(new(1,budget.MemoryBytes,1,4),new Dictionary<string,TenantCapacity>(StringComparer.Ordinal){{scope.TenantId,new(1,budget.MemoryBytes,1,2)}});
            var boundary=new WorkerProcessBoundary(new LinuxCgroupScopeFactory(deployment.CgroupRoot),
                new(deployment.Dotnet,[deployment.Bootstrap],temp),512*1024);
            var executor=new WorkerExecutor(gov,boundary);
            async Task<(BoundaryResult Result,FactoryWorkerReply? Reply)> Stage(string name)
            {
                token.ThrowIfCancellationRequested();
                var remaining=budget.Deadline-watch.Elapsed;if(remaining<=TimeSpan.Zero)throw new OperationCanceledException(token);
                var key=new WorkerRunKey(scope.TenantId,scope.ModelId,scope.RevisionId,scope.RunId+"-"+name);
                if(gov.Submit(new(key,budget with{Deadline=remaining},scope.RawSha256))!=Admission.Accepted)throw new InvalidOperationException("worker admission");
                var lease=gov.TryAcquire()??throw new InvalidOperationException("worker lease");
                using var revoke=token.Register(()=>gov.Cancel(key));
                token.ThrowIfCancellationRequested();
                started++;
                (WorkerCompletion completion,BoundaryResult result) executed;
                try{
                    string[] args=name=="repair"?[deployment.Worker,name,frozen,scope.RunId,proofPath,previousSource,revision!.RunId,previousProof]:[deployment.Worker,name,frozen,scope.RunId,proofPath];
                    executed=await executor.RunAsync(lease,new(deployment.Dotnet,[..args],temp),token);
                }
                catch(InvalidOperationException)when(token.IsCancellationRequested){throw new OperationCanceledException(token);}
                var (completion,result)=executed;
                if(result.Termination==Termination.Timeout)result=result with{Diagnostic="worker.timeout"};
                else if(result.Termination==Termination.Cancelled)result=result with{Diagnostic="worker.cancelled"};
                clean&=result.CleanupConfirmed;
                if(result.ScopePeakBytes is {} b)peak=Math.Max(peak??0,b);
                if(!completion.CandidateEligible||result.Candidate is null)return(result,null);
                return(result,JsonSerializer.Deserialize<FactoryWorkerReply>(result.Candidate,FactoryWire.Options));
            }
            FactorySavedEvidence? existing=null;byte[] proof;
            if(verifyOnly)
            {
                existing=JsonSerializer.Deserialize<FactorySavedEvidence>(FactoryWire.ReadBounded(destination,512*1024),FactoryWire.Options);
                if(existing is null||existing.Contract!=EvidenceContract||existing.Scope!=scope||existing.Proof.Length is <1 or >FactoryProfile.MaxProofBytes)
                    return Outcome("Rejected",Termination.Completed,"factory.evidenceScope");
                proof=existing.Proof;
            }
            else
            {
                var (worker,reply)=await Stage(revision is null?"solve":"repair");
                if(reply is null)return Outcome("Unknown",worker.Termination,worker.Diagnostic);
                if(reply.Status!="Completed"||reply.Proof is null)return Outcome(reply.Status,reply.Status=="Failed"?Termination.Failed:Termination.Completed,reply.Diagnostic);
                proof=reply.Proof;
                revisionMode=reply.RevisionMode;reused=reply.ReusedProducts;reoptimized=reply.ReoptimizedProducts;
                if(revision is not null&&(revisionMode is not ("BoundedRepair" or "FullFallback")||reused is null||reoptimized is null))return Outcome("Rejected",Termination.Completed,"factory.revisionTelemetry");
                if(proof.Length is <1 or >FactoryProfile.MaxProofBytes)return Outcome("Rejected",Termination.Completed,"factory.proofSize");
            }
            await File.WriteAllBytesAsync(proofPath,proof,token);
            var (verifier,checkedReply)=await Stage("verify");
            if(checkedReply is null)return Outcome("Unknown",verifier.Termination,verifier.Diagnostic);
            if(checkedReply.Status!="Completed"||checkedReply.Verification is not {} verified)return Outcome(checkedReply.Status,checkedReply.Status=="Failed"?Termination.Failed:Termination.Completed,checkedReply.Diagnostic);
            if(verified.Scope!=scope||verified.EvidenceSha256!=FactoryProfile.Hash(proof)||verified.VerifierVersion!=FactoryProfile.VerifierVersion||
                verified.VerifierArtifactSha256!=FactoryProfile.ArtifactSha256()||verified.Status is not (MathematicalStatus.Optimal or MathematicalStatus.Infeasible))
                return Outcome("Rejected",Termination.Completed,"factory.verifierBinding");
            if(existing is not null&&!Equal(existing.Verification,verified))return Outcome("Rejected",Termination.Completed,"factory.savedEvidenceMismatch");
            token.ThrowIfCancellationRequested();
            if(verifyOnly&&exportDestination is null)return Outcome(verified.Status.ToString(),Termination.Completed,null,verified);
            var data=JsonSerializer.SerializeToUtf8Bytes(new FactorySavedEvidence(EvidenceContract,scope,proof,verified),FactoryWire.Options);
            string dest=Path.GetFullPath(exportDestination??destination);
            string staged=dest+".tmp-"+Guid.NewGuid().ToString("N");
            var publishGate=new object();bool revoked=false;
            using var fence=token.Register(()=>{lock(publishGate)revoked=true;});
            try
            {
                // Local linearization point: cancellation wins until publication acquires the fence. No result overwrite.
                using(var fs=new FileStream(staged,FileMode.CreateNew,FileAccess.Write,FileShare.None,4096,FileOptions.WriteThrough))
                {if(!OperatingSystem.IsWindows())File.SetUnixFileMode(staged,UnixFileMode.UserRead|UnixFileMode.UserWrite);await fs.WriteAsync(data,token);fs.Flush(true);}
                lock(publishGate){if(revoked||token.IsCancellationRequested)throw new OperationCanceledException(token);File.Move(staged,dest,false);}
            }
            finally{if(File.Exists(staged))File.Delete(staged);}
            return Outcome(verified.Status.ToString(),Termination.Completed,null,verified,true);
        }
        catch(OperationCanceledException){return Outcome("Unknown",ct.IsCancellationRequested?Termination.Cancelled:Termination.Timeout,ct.IsCancellationRequested?"worker.cancelled":"worker.timeout");}
        catch(ContractException e){return Outcome("Rejected",Termination.Completed,e.Code);}
        catch(NotSupportedException){return Outcome("Unsupported",Termination.Completed,"factory.profile");}
        catch(Exception e)when(e is JsonException or ArgumentException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException or DivideByZeroException)
        {return Outcome("Rejected",Termination.Completed,"factory.invalidModelOrProof");}
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){return Outcome("Unknown",Termination.Failed,"factory.io");}
        finally{if(temp is not null&&clean)Directory.Delete(temp,true);}
    }
    private static bool Equal(FactoryVerificationResult a,FactoryVerificationResult b)=>
        a with{Incumbent=null}==b with{Incumbent=null}&&
        (a.Incumbent is null&&b.Incumbent is null||a.Incumbent is not null&&b.Incumbent is not null&&a.Incumbent.Count==b.Incumbent.Count&&a.Incumbent.All(x=>b.Incumbent.TryGetValue(x.Key,out var v)&&v==x.Value));
}
