using System.Diagnostics;
using WowDi.IndustrialPlanning;
namespace WowDi.JointPlanning;
public static class JointPolicySolver
{
    public static JointPolicyRun Solve(JointPolicyModel model,int seconds,CancellationToken ct=default)
    {
        if(seconds is <1 or >120)throw new StudyException("Invalid policy deadline.");
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(ct,timeout.Token);
        var watch=Stopwatch.StartNew();var proofs=new List<JointScenarioProof>();
        try
        {
            foreach(var scenario in model.Source.Scenarios)
            {
                stop.Token.ThrowIfCancellationRequested();
                var r=JointSolver.Solve(JointModel.Read(StudyWire.Encode(scenario.Model)),Math.Max(1,(int)Math.Ceiling(seconds-watch.Elapsed.TotalSeconds)),stop.Token);
                if(r.Evidence is null)return new("Unknown",Reason:"Uncertified scenario.");
                proofs.Add(new(scenario.Id,r.Evidence));
            }
            var proof=new JointPolicyProof("wowdi.joint-policy-proof/1",model.Hash,proofs.ToArray());
            var verdict=JointPolicyVerifier.Replay(model,proof,stop.Token);
            return new(verdict.Status,proof,verdict);
        }
        catch(OperationCanceledException)when(!ct.IsCancellationRequested){return new("Unknown",Reason:"Policy deadline.");}
    }
}
