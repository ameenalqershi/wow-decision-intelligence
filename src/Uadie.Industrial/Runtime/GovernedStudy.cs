using System.Diagnostics;
using WowDi.Runtime.Governance;
using WowDi.Solver.Contracts;
using WowDi.Uadie.Factory.Verification;

namespace WowDi.IndustrialPlanning;

public sealed record IndustrialDeployment(bool Enabled,string Dotnet,string Bootstrap,string Worker,string CgroupRoot);
public sealed record IndustrialWorkerReply(string Status,[property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.Never)] string? Diagnostic,string SourceSha256,string VerifierBuildSha256,
    string? Method=null,byte[]? Proof=null,string? ProofSha256=null,StudyVerdict? Verdict=null,string[]? Missing=null);
public sealed record GovernedStudyOutcome(string Status,[property:System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<Termination>))] Termination Termination,string? Diagnostic,string SourceSha256,
    StudyVerdict? Result,string? Method,string[] Missing,bool Saved,int WorkersStarted,bool CleanupConfirmed,
    long ElapsedMs,long? WorkerPeakBytes,long HostPeakBytes,int? ProofBytes);

// Local host execution port. All executable paths originate from the trusted deployment registry.
// No durable multi-host lease or network tenant authorization is implied.
public sealed class GovernedStudy(IndustrialDeployment deployment)
{
    public const int MaxReplyBytes=16*1024*1024;
    public const int MaxProofBytes=10*1024*1024;
    public async Task<GovernedStudyOutcome> ExecuteAsync(ReadOnlyMemory<byte> source,string evidence,string trustedTenant,string run,
        string goal,WorkerBudget budget,bool verifyOnly,CancellationToken ct=default)
    {
        var clock=Stopwatch.StartNew();int started=0;bool clean=true;long? peak=null;string? temp=null;
        string hash="";string? method=null;int? proofBytes=null;
        GovernedStudyOutcome End(string status,Termination termination,string? diagnostic=null,StudyVerdict? result=null,
            string[]? missing=null,bool saved=false)=>new(status,termination,diagnostic,hash,result,method,missing??[],saved,started,clean,
                clock.ElapsedMilliseconds,peak,Process.GetCurrentProcess().PeakWorkingSet64,proofBytes);
        if(!deployment.Enabled)return End("Unsupported",Termination.Completed,"industrial.worker.optIn");
        if(!OperatingSystem.IsLinux()||!File.Exists(deployment.Dotnet)||!File.Exists(deployment.Bootstrap)||!File.Exists(deployment.Worker)||
            string.IsNullOrWhiteSpace(deployment.CgroupRoot))return End("Unsupported",Termination.Completed,"industrial.worker.deployment");
        if(budget.Threads!=1||budget.MemoryBytes<64*1024*1024||budget.MemoryBytes>768*1024*1024||
            budget.Deadline<=TimeSpan.Zero||budget.Deadline>TimeSpan.FromSeconds(120)||(goal is not ("min-cost" or "min-net-cost" or "min-fefo" or "feasibility")&&!goal.StartsWith("min-metric:",StringComparison.Ordinal))||
            string.IsNullOrWhiteSpace(run)||run.Length>240||run.Trim()!=run||run.Any(char.IsControl))
            return End("Rejected",Termination.Completed,"industrial.worker.arguments");
        using var deadline=new CancellationTokenSource(budget.Deadline);
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(ct,deadline.Token);
        var token=stop.Token;
        try
        {
            token.ThrowIfCancellationRequested();
            if(source.Length is <1 or >StudyWire.MaximumBytes)throw new StudyException("Invalid source size.");
            var bytes=source.ToArray();var study=IndustrialStudy.Read(bytes);hash=study.SourceSha256;
            var data=study.Data;
            if(trustedTenant!=data.TenantId)return End("Rejected",Termination.Completed,"industrial.worker.tenant");
            temp=Directory.CreateTempSubdirectory("wowdi-industrial-").FullName;
            string frozen=Path.Combine(temp,"source.json"),proofPath=Path.Combine(temp,"proof.json");
            await File.WriteAllBytesAsync(frozen,bytes,token);
            var governor=new WorkerGovernor(new(1,budget.MemoryBytes,1,4),
                new Dictionary<string,TenantCapacity>(StringComparer.Ordinal){{trustedTenant,new(1,budget.MemoryBytes,1,2)}});
            var executor=new WorkerExecutor(governor,new WorkerProcessBoundary(new LinuxCgroupScopeFactory(deployment.CgroupRoot),
                new(deployment.Dotnet,[deployment.Bootstrap],temp),MaxReplyBytes));
            async Task<(BoundaryResult Boundary,IndustrialWorkerReply? Reply)> Stage(string stage)
            {
                token.ThrowIfCancellationRequested();
                var remaining=budget.Deadline-clock.Elapsed;
                if(remaining<=TimeSpan.Zero)throw new OperationCanceledException(token);
                var key=new WorkerRunKey(data.TenantId,data.ModelId,data.RevisionId,run+"-"+stage);
                if(governor.Submit(new(key,budget with{Deadline=remaining},hash))!=WowDi.Runtime.Governance.Admission.Accepted)
                    throw new InvalidOperationException("industrial worker admission");
                var lease=governor.TryAcquire()??throw new InvalidOperationException("industrial worker lease");
                using var revoke=token.Register(()=>governor.Cancel(key));
                token.ThrowIfCancellationRequested();started++;
                var nativeSeconds=Math.Clamp((int)Math.Ceiling(remaining.TotalSeconds),1,120).ToString(System.Globalization.CultureInfo.InvariantCulture);
                (WorkerCompletion completion,BoundaryResult result) executed;
                try{executed=await executor.RunAsync(lease,new(deployment.Dotnet,[deployment.Worker,"industrial-"+stage,frozen,proofPath,goal,nativeSeconds],temp),token);}
                catch(InvalidOperationException)when(token.IsCancellationRequested){throw new OperationCanceledException(token);}
                var (completion,result)=executed;
                clean&=result.CleanupConfirmed;
                if(result.ScopePeakBytes is {} p)peak=Math.Max(peak??0,p);
                if(!completion.CandidateEligible||result.Candidate is null)return(result,null);
                var reply=StudyWire.Decode<IndustrialWorkerReply>(result.Candidate);
                if(reply.SourceSha256!=hash||reply.VerifierBuildSha256!=FactoryProfile.ArtifactSha256())throw new StudyException("Worker source or verifier identity mismatch.");
                return(result,reply);
            }
            GovernedStudyOutcome Stopped(BoundaryResult b)=>End("Unknown",
                ct.IsCancellationRequested?Termination.Cancelled:deadline.IsCancellationRequested?Termination.Timeout:b.Termination,
                ct.IsCancellationRequested?"worker.cancelled":deadline.IsCancellationRequested?"worker.timeout":b.Diagnostic);
            byte[] proof;
            if(verifyOnly)proof=FactoryWire.ReadBounded(evidence,MaxProofBytes);
            else
            {
                var (boundary,reply)=await Stage("solve");
                if(reply is null)return Stopped(boundary);
                method=reply.Method;
                if(reply.Proof is null)
                {
                    if(reply.Status is not ("NeedsData" or "Unknown" or "Unsupported" or "Rejected" or "Failed"))throw new StudyException("Worker omitted required proof.");
                    return End(reply.Status,reply.Status=="Failed"?Termination.Failed:Termination.Completed,reply.Diagnostic,missing:reply.Missing);
                }
                if(reply.Proof.Length is <1 or >MaxProofBytes||reply.ProofSha256!=StudyWire.Hash(reply.Proof))
                    throw new StudyException("Worker proof identity or size mismatch.");
                proof=reply.Proof;
            }
            proofBytes=proof.Length;
            var witness=StudyWire.Decode<StudyEvidence>(proof);
            if(!verifyOnly&&witness.Goal!=goal)throw new StudyException("Worker changed requested goal.");
            await File.WriteAllBytesAsync(proofPath,proof,token);
            var (verification,checkedReply)=await Stage("verify");
            if(checkedReply is null)return Stopped(verification);
            if(checkedReply.Verdict is not {} verdict)
            {
                if(checkedReply.Status is not ("Rejected" or "Unsupported" or "Failed"))throw new StudyException("Worker omitted independent verdict.");
                return End(checkedReply.Status,checkedReply.Status=="Failed"?Termination.Failed:Termination.Completed,checkedReply.Diagnostic);
            }
            if(checkedReply.ProofSha256!=StudyWire.Hash(proof)||checkedReply.Status!=verdict.Status||
                verdict.Status is not ("ProvenOptimal" or "ProvenInfeasible" or "CertifiedGap" or "VerifiedFeasible"))
                throw new StudyException("Independent verifier reply mismatch.");
            token.ThrowIfCancellationRequested();
            if(verifyOnly)return End(verdict.Status,Termination.Completed,result:verdict);
            // Local publication linearization fence. Create-only output, no publication after revocation.
            string target=Path.GetFullPath(evidence),staged=target+".tmp-"+Guid.NewGuid().ToString("N");
            var gate=new object();bool revoked=false;
            using var fence=token.Register(()=>{lock(gate)revoked=true;});
            try
            {
                var opts=new FileStreamOptions{Mode=FileMode.CreateNew,Access=FileAccess.Write,Share=FileShare.None,Options=FileOptions.WriteThrough};
                if(!OperatingSystem.IsWindows())opts.UnixCreateMode=UnixFileMode.UserRead|UnixFileMode.UserWrite;
                using(var stream=new FileStream(staged,opts)){await stream.WriteAsync(proof,token);stream.Flush(true);}
                lock(gate){if(revoked||token.IsCancellationRequested)throw new OperationCanceledException(token);File.Move(staged,target,false);}
            }
            finally{File.Delete(staged);}
            return End(verdict.Status,Termination.Completed,result:verdict,saved:true);
        }
        catch(OperationCanceledException){return End("Unknown",ct.IsCancellationRequested?Termination.Cancelled:Termination.Timeout,ct.IsCancellationRequested?"worker.cancelled":"worker.timeout");}
        catch(Exception e)when(e is StudyException or WowDi.Contracts.ContractException or System.Text.Json.JsonException or ArgumentException or ArithmeticException or InvalidOperationException)
        {return End("Rejected",Termination.Completed,e is StudyException?e.Message:"industrial.worker.invalid");}
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){return End("Unknown",Termination.Failed,"industrial.worker.io");}
        finally{if(temp is not null&&clean)Directory.Delete(temp,true);}
    }
}
