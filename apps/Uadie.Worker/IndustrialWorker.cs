using WowDi.IndustrialPlanning;
using WowDi.Uadie.Factory.Verification;
internal static class IndustrialWorker
{
    internal static int Run(string[] args)
    {
        string hash="";
        IndustrialWorkerReply reply;
        try
        {
            if(args.Length!=5||args[0] is not ("industrial-solve" or "industrial-verify")||
                !int.TryParse(args[4],out var seconds)||seconds is <1 or >120)throw new StudyException("Invalid worker arguments.");
            var study=IndustrialStudy.Read(StudyWire.ReadFile(args[1]));hash=study.SourceSha256;
            if(args[0]=="industrial-solve")
            {
                var run=StudySolver.Solve(study,args[3],seconds);
                byte[]? proof=run.Evidence is null?null:StudyWire.Encode(run.Evidence);
                if(proof?.Length>GovernedStudy.MaxProofBytes)throw new NotSupportedException("Proof exceeds governed transport limit.");
                reply=new(run.Status,null,hash,FactoryProfile.ArtifactSha256(),run.Method,proof,proof is null?null:StudyWire.Hash(proof),Missing:run.Missing);
            }
            else
            {
                var proof=FactoryWire.ReadBounded(args[2],GovernedStudy.MaxProofBytes);
                var result=StudyVerifier.Verify(study,StudyWire.Decode<StudyEvidence>(proof));
                reply=new(result.Status,null,hash,FactoryProfile.ArtifactSha256(),ProofSha256:StudyWire.Hash(proof),Verdict:result);
            }
        }
        catch(StudyException e){reply=new("Rejected",e.Message,hash,FactoryProfile.ArtifactSha256());}
        catch(NotSupportedException){reply=new("Unsupported","industrial.worker.profile",hash,FactoryProfile.ArtifactSha256());}
        catch(Exception e)when(e is System.Text.Json.JsonException or ArgumentException or ArithmeticException or InvalidOperationException or WowDi.Contracts.ContractException)
        {reply=new("Rejected","industrial.worker.invalid",hash,FactoryProfile.ArtifactSha256());}
        catch(Exception e)when(e is IOException or UnauthorizedAccessException)
        {reply=new("Failed","industrial.worker.io",hash,FactoryProfile.ArtifactSha256());}
        Console.OpenStandardOutput().Write(StudyWire.Encode(reply));
        return 0;
    }
}
