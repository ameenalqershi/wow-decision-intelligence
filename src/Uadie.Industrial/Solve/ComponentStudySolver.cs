using System.Diagnostics;
using WowDi.Research.Sparse;
namespace WowDi.IndustrialPlanning;

public static partial class StudySolver
{
    private static StudyRun? TryComponents(IndustrialStudy study,string goal,int seconds,CancellationToken ct,bool enableAffineReduction)
    {
        var parts=StudyComponents.Discover(study.Data,ct);
        if(parts is null)return null;
        var timer=Stopwatch.StartNew();
        var entries=new List<StudyComponentProof>();
        var combined=new Dictionary<string,Q>(StringComparer.Ordinal);
        StudyRun Unknown()=>new("Unknown","exact-component-composition",null,null,[]);
        for(int i=0;i<parts.Length;i++)
        {
            ct.ThrowIfCancellationRequested();
            double remaining=seconds-timer.Elapsed.TotalSeconds;
            if(remaining<1)return Unknown();
            var r=Solve(parts[i],enableAffineReduction,goal,(int)Math.Floor(remaining),ct);
            if(r.Evidence is null)return Unknown();
            if(r.Status=="ProvenInfeasible")
            {
                var exclusion=StudyVerifier.Evidence(study,goal,"component-infeasibility",[],[]) with{Components=[new(i,r.Evidence)]};
                return Checked(exclusion);
            }
            if(r.Status is not ("ProvenOptimal" or "CertifiedGap"))return Unknown();
            entries.Add(new(i,r.Evidence));
            foreach(var (id,x) in r.Evidence.Decisions)combined.Add(id,x);
        }
        return Checked(StudyVerifier.Evidence(study,goal,"component-plan",combined,[]) with{Components=entries.ToArray()});
        StudyRun Checked(StudyEvidence proof)
        {
            double remaining=seconds-timer.Elapsed.TotalSeconds;
            if(remaining<=0)return Unknown();
            using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(remaining));
            using var linked=CancellationTokenSource.CreateLinkedTokenSource(ct,deadline.Token);
            try
            {
                var verdict=StudyVerifier.Verify(study,proof,linked.Token);
                return new(verdict.Status,"exact-component-composition",verdict,proof,[]);
            }
            catch(OperationCanceledException)when(!ct.IsCancellationRequested){return Unknown();}
        }
    }
}
