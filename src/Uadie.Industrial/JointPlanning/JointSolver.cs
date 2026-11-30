using System.Diagnostics;
using WowDi.IndustrialPlanning;
namespace WowDi.JointPlanning;
public static class JointSolver
{
    public static JointRun Solve(JointModel model,int seconds,CancellationToken ct=default)
    {
        if(seconds is <1 or >120)throw new StudyException("Invalid joint time budget.");
        var watch=Stopwatch.StartNew();
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        using var linked=CancellationTokenSource.CreateLinkedTokenSource(ct,deadline.Token);
        var token=linked.Token;
        try
        {
            var leaves=new List<JointLeaf>();
            for(int mask=0;mask<model.Count;mask++)
            {
                token.ThrowIfCancellationRequested();
                var (plan,schedule)=model.Subproblem(mask);
                var p=StudySolver.Solve(plan,seconds:Math.Max(1,(int)Math.Ceiling(seconds-watch.Elapsed.TotalSeconds)),token:token);
                if(p.Evidence is null||p.Status is not ("ProvenOptimal" or "ProvenInfeasible"))return new("Unknown",Reason:"Uncertified quantity subproblem.");
                if(p.Status=="ProvenInfeasible"){leaves.Add(new(mask,p.Evidence));continue;}
                var s=ScheduleSolver.Solve(schedule,token);
                if(s.Evidence is null)return new("Unknown",Reason:"Uncertified schedule subproblem.");
                leaves.Add(new(mask,p.Evidence,s.Evidence));
            }
            var proof=new JointProof("wowdi.joint-production-proof/1",model.Hash,leaves.ToArray());
            var verified=JointVerifier.Replay(model,proof,token);
            return new(verified.Status,proof,verified);
        }
        catch(OperationCanceledException)when(!ct.IsCancellationRequested){return new("Unknown",Reason:"Joint deadline.");}
    }
}
