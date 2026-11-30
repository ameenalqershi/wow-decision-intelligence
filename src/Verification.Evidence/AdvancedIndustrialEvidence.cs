using WowDi.IndustrialPlanning;
using WowDi.JointPlanning;
using WowDi.PreciseScheduling;
using WowDi.Uadie.Factory.Verification;

namespace WowDi.Verification.Evidence;
public sealed partial class IndustrialStudyEvidence
{
    public const string ScheduleProfile="wowdi.s10/precise-schedule/1";
    public const string JointProfile="wowdi.s10/joint-production/1";
    public const string PolicyProfile="wowdi.s10/joint-policy/1";
    public const string LexProfile="wowdi.s10/industrial-lex/1";
    public const string ParetoProfile="wowdi.s10/industrial-pareto/1";
    public const int AdvancedInputLimit=1048576;
    internal static IndustrialStudyEvidence Rebuild(string profile,string tenant,string run,ReadOnlyMemory<byte> source,ReadOnlyMemory<byte> proof,CancellationToken ct)
        =>profile==Profile?Capture(tenant,run,source,proof,ct):CaptureAdvanced(profile,tenant,run,source,proof,ct);
    private static void CheckAdvancedSize(ReadOnlyMemory<byte> source)
    {
        if(source.Length is <1 or >AdvancedInputLimit)throw EvidenceRecord.Error("advancedIndustrialSize");
    }
    public static (string TenantId,string ModelId,string RevisionId) AdvancedIdentity(string profile,ReadOnlyMemory<byte> source)
    {
        CheckAdvancedSize(source);
        return profile switch
        {
            ScheduleProfile=>ScheduleIdentity(AdmittedSchedule.Read(source.ToArray()).Original),
            JointProfile=>PlanIdentity(JointModel.Read(source.ToArray()).Source.Planning),
            PolicyProfile=>PolicyIdentity(JointPolicyModel.Read(source.ToArray())),
            LexProfile=>LexIdentity(LexModel.Read(source.ToArray())),
            ParetoProfile=>ParetoIdentity(ParetoModel.Read(source.ToArray())),
            _=>throw EvidenceRecord.Error("advancedIndustrialProfile")
        };
    }
    private static (string,string,string) ScheduleIdentity(ScheduleSource s)=>(s.TenantId,s.ModelId,s.RevisionId);
    private static (string,string,string) PlanIdentity(StudyData s)=>(s.TenantId,s.ModelId,s.RevisionId);
    // A policy comprises multiple original scenario revisions, so its immutable revision
    // is the full policy source identity rather than any one scenario revision.
    private static (string,string,string) PolicyIdentity(JointPolicyModel p)
    {var s=p.Source.Scenarios[0].Model.Planning;return(s.TenantId,s.ModelId,"policy-"+p.Hash);}
    private static (string,string,string) LexIdentity(LexModel p)
    {var s=p.Source.Model;return(s.TenantId,s.ModelId,"lex-"+p.Hash);}
    private static (string,string,string) ParetoIdentity(ParetoModel p)
    {var s=p.Source.Model;return(s.TenantId,s.ModelId,"pareto-"+p.Hash);}
    public static IndustrialStudyEvidence CaptureAdvanced(string profile,string trustedTenant,string run,ReadOnlyMemory<byte> source,ReadOnlyMemory<byte> proof,CancellationToken ct=default)
    {
        ct.ThrowIfCancellationRequested();
        CheckAdvancedSize(source);CheckAdvancedSize(proof);
        var raw=source.ToArray();var certificate=proof.ToArray();
        var (tenant,model,revision)=AdvancedIdentity(profile,raw);
        if(tenant!=trustedTenant||!EvidenceRecord.Id(tenant)||!EvidenceRecord.Id(model)||!EvidenceRecord.Id(revision)||!EvidenceRecord.Id(run))
            throw EvidenceRecord.Error("scope");
        byte[] assessment;StudyVerdict summary;
        switch(profile)
        {
            case ScheduleProfile:
                var schedule=ScheduleVerifier.Replay(AdmittedSchedule.Read(raw),StudyWire.Decode<ScheduleProof>(certificate),ct);
                assessment=StudyWire.Encode(schedule);summary=new(schedule.Status,ProofKind:ScheduleProfile);break;
            case JointProfile:
                var joint=JointVerifier.Replay(JointModel.Read(raw),StudyWire.Decode<JointProof>(certificate),ct);
                assessment=StudyWire.Encode(joint);summary=new(joint.Status,joint.Objective,joint.Bound,joint.Objective-joint.Bound,ProofKind:JointProfile);break;
            case PolicyProfile:
                var policy=JointPolicyVerifier.Replay(JointPolicyModel.Read(raw),StudyWire.Decode<JointPolicyProof>(certificate),ct);
                assessment=StudyWire.Encode(policy);summary=new(policy.Status,policy.Objective,policy.Bound,policy.Objective-policy.Bound,ProofKind:PolicyProfile);break;
            case LexProfile:
                var lex=LexVerifier.Replay(LexModel.Read(raw),StudyWire.Decode<LexProof>(certificate),ct);
                assessment=StudyWire.Encode(lex);summary=new(lex.Status,ProofKind:LexProfile);break;
            case ParetoProfile:
                var pareto=ParetoVerifier.Replay(ParetoModel.Read(raw),StudyWire.Decode<ParetoProof>(certificate),ct);
                assessment=StudyWire.Encode(pareto);summary=new(pareto.Status,ProofKind:ParetoProfile);break;
            default:throw EvidenceRecord.Error("advancedIndustrialProfile");
        }
        if((long)raw.Length+certificate.Length+assessment.Length>MaximumTotalBytes)throw EvidenceRecord.Error("advancedIndustrialSize");
        var manifest=new IndustrialEvidenceManifest(profile,tenant,model,revision,run,StudyWire.Hash(raw),StudyWire.Hash(certificate),StudyWire.Hash(assessment),FactoryProfile.ArtifactSha256());
        ct.ThrowIfCancellationRequested();
        return new(manifest,raw,certificate,assessment,summary);
    }
}
