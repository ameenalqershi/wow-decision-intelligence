using System.Collections.Immutable;
using System.Text.Json;
using WowDi.ModelRegistry;
using WowDi.Solver.Contracts;
using WowDi.Uadie.Factory.Verification;
using WowDi.Udir;
using WowDi.Verification.Bounds;

namespace WowDi.Verification.Evidence;

public sealed partial class EvidenceRecord
{
    public const string FactoryVerifierProfile="wowdi.s10/uadie.factory/1";
    private sealed record FactorySettings(string Profile,byte[] Proof);
    // Canonical UDIR only: M11 stores the canonical document, not arbitrary raw formatting.
    // The exact original factory CSV/JSON is retrieved from M11 and independently checked.
    private static byte[] FactoryCatalog()=>Encode(new MeasurementSnapshot(
        [new("day","time","86400"),new("batch","batch","1"),new("item","item","1"),new("labor","labor","1"),
         new("energy","energy","1"),new("material","material","1"),new("cost","cost","1")],[],["factory"]));

    public static EvidenceRecord CaptureFactory(StoredRevision revision,string trustedTenant,string runId,RunInvocation invocation,
        ReadOnlyMemory<byte> proof,Measurement resources,CancellationToken ct=default)
    {
        ct.ThrowIfCancellationRequested();
        var doc=revision.Document;var raw=doc.Write();var scope=FactoryProfile.Scope(raw,runId);
        if(scope.TenantId!=trustedTenant)throw Error("scope");
        var catalog=FactoryCatalog();
        var binding=new EvidenceBinding(new(scope.TenantId,scope.ModelId,scope.RevisionId,scope.RunId,scope.CanonicalSha256),null,Hash(catalog));
        ValidateInvocation(invocation);
        var inputs=ValidateRevision(revision,binding,ct);
        var settings=Encode(new FactorySettings(FactoryProfile.Id,Copy(proof,FactoryProfile.MaxProofBytes)));
        if(settings.Length>65536)throw Error("size");
        var verified=VerifyFactory(revision,binding,invocation,catalog,settings,ct);
        var caps=FactoryProfile.Capabilities;
        var result=FactoryResult(verified,resources);
        result.ValidateAgainst(doc,caps);
        var assessment=FactoryAssessment(binding,verified,result);
        var capabilityBytes=Encode(caps);var resultBytes=Encode(result);var assessmentBytes=Encode(assessment);
        var manifest=new EvidenceManifest(binding,invocation,inputs,Hash(capabilityBytes),Hash(resultBytes),Hash(assessmentBytes),
            Hash(settings),FactoryVerifierProfile,null);
        var manifestBytes=Encode(new{contract=ContractId,version="1.0",payload=manifest});
        return new(manifest,manifestBytes,catalog,capabilityBytes,resultBytes,assessmentBytes,settings,assessment);
    }

    private static FactoryVerificationResult VerifyFactory(StoredRevision revision,EvidenceBinding binding,RunInvocation invocation,
        byte[] catalog,byte[] settings,CancellationToken ct)
    {
        if(binding.FactsSha256 is not null||invocation.ProfileId!=FactoryProfile.Id||invocation.VerifierBuildSha256!=FactoryProfile.ArtifactSha256()||
            invocation.RuntimeClass!=FactoryProfile.Identity.RuntimeId||invocation.Enumerate||!catalog.AsSpan().SequenceEqual(FactoryCatalog()))
            throw Error("factoryProfile");
        var doc=revision.Document;var raw=doc.Write();var model=doc.Model;
        if(model.InputDigests.Length!=1||model.Sources.Length!=1||!revision.Inputs.TryGetValue(model.InputDigests[0],out var source))
            throw Error("factorySource");
        FactorySourceAdmission.VerifyMapping(source.ToArray(),raw,ct);
        var data=Decode<FactorySettings>(settings);
        if(data.Profile!=FactoryProfile.Id||data.Proof is null)throw Error("factoryProof");
        return EvidenceClassifier.AssessFactory(raw,FactoryProfile.Scope(raw,binding.Scope.RunId),data.Proof,ct);
    }

    private static SolverResult FactoryResult(FactoryVerificationResult verified,Measurement resources)
    {
        var scope=verified.Scope;var evidence=new WowDi.Solver.Contracts.Evidence(EvidenceSource.IndependentCertificate,verified.EvidenceSha256);
        return new(scope.TenantId,scope.ModelId,scope.RevisionId,scope.RunId,FactoryProfile.Identity,verified.Status,Termination.Completed,
            verified.Incumbent,[new(verified.ObjectiveId!,verified.Objective,verified.Bound is null?null:new(verified.Bound,Direction.Minimize,evidence),"0","0")],
            evidence,resources);
    }
    private static BoundAssessment FactoryAssessment(EvidenceBinding binding,FactoryVerificationResult v,SolverResult result)
    {
        bool optimal=v.Status==MathematicalStatus.Optimal;
        var strength=EvidenceStrength.IndependentExactFactoryProof;
        return new(binding,false,null,v.Status,result.Termination,strength,v.Objective,v.Bound,optimal?strength:EvidenceStrength.None,
            optimal?"0":null,optimal?"0":null,null,result.MathematicalStatus,result.StatusEvidence,v.ObjectiveId,Direction.Minimize,v.Unit,null,"0","0",result.Solver,result.Objectives.Single().Bound);
    }

    private static BoundAssessment RecomputeFactory(StoredRevision revision,EvidenceBinding binding,RunInvocation invocation,
        byte[] catalog,SolverCapabilities caps,SolverResult result,byte[] settings,CancellationToken ct)
    {
        var verified=VerifyFactory(revision,binding,invocation,catalog,settings,ct);
        if(!Encode(caps).AsSpan().SequenceEqual(Encode(FactoryProfile.Capabilities))||
            !Encode(result).AsSpan().SequenceEqual(Encode(FactoryResult(verified,result.Resources))))
            throw Error("factoryResultMismatch");
        result.ValidateAgainst(revision.Document,caps);
        return FactoryAssessment(binding,verified,result);
    }
}
