using System.Diagnostics;
namespace WowDi.IndustrialPlanning;
public static class LexSolver
{
    public static LexRun Solve(LexModel model,int seconds=30,CancellationToken ct=default)
    {
        if(seconds is <1 or >120)throw new StudyException("Invalid lexicographic deadline.");
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        using var linked=CancellationTokenSource.CreateLinkedTokenSource(ct,deadline.Token);
        var token=linked.Token;var clock=Stopwatch.StartNew();
        var s=model.Source;var d=s.Model;var stages=new List<StudyEvidence>();
        try
        {
            for(int i=0;i<s.Objectives.Length;i++)
            {
                token.ThrowIfCancellationRequested();
                var r=StudySolver.Solve(IndustrialStudy.Read(StudyWire.Encode(d)),s.Objectives[i],Math.Max(1,(int)Math.Ceiling(seconds-clock.Elapsed.TotalSeconds)),token);
                if(r.Evidence is null||r.Status is not ("ProvenOptimal" or "ProvenInfeasible"))return new("Unknown",Reason:"Uncertified lexicographic stage "+i);
                stages.Add(r.Evidence);
                if(r.Status=="ProvenInfeasible")break;
                if(i+1<s.Objectives.Length)d=LexModel.Lock(d,s.Objectives[i],r.Result!.Objective!.Value,i);
            }
            var proof=new LexProof("wowdi.industrial-lex-proof/1",model.Hash,stages.ToArray());
            var verdict=LexVerifier.Replay(model,proof,token);
            return new(verdict.Status,proof,verdict);
        }
        catch(OperationCanceledException)when(!ct.IsCancellationRequested){return new("Unknown",Reason:"Lexicographic deadline.");}
    }
}
