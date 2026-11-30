using WowDi.Research.Sparse;
namespace WowDi.IndustrialPlanning;

internal static class LinkedCapacitySolver
{
    internal static StudyRun Solve(IndustrialStudy study,CancellationToken ct)
    {
        var p=LinkedCapacityProfile.Read(study.Data);int capacity=p.StateCount-1;
        // Backward remaining-capacity DP, storing one chosen offer per state.
        // The independent verifier instead builds a forward exact-use frontier.
        Q?[] tail=new Q?[capacity+1];Array.Fill(tail,Q.Zero);
        var choices=new byte[p.Groups.Length][];
        for(int i=p.Groups.Length-1;i>=0;i--)
        {
            ct.ThrowIfCancellationRequested();
            var next=new Q?[capacity+1];var chosen=new byte[capacity+1];
            var group=p.Groups[i];
            for(int c=0;c<=capacity;c++)
            {
                ct.ThrowIfCancellationRequested();
                for(int j=0;j<group.Length;j++)
                {
                    var offer=group[j];
                    int remaining=c;bool fits=true;
                    for(int k=0;k<p.Capacities.Length;k++)
                    {
                        int coordinate=(c/p.Strides[k])%(p.Capacities[k]+1);
                        if(offer.Uses[k]>coordinate){fits=false;break;}
                        remaining-=offer.Uses[k]*p.Strides[k];
                    }
                    if(!fits||tail[remaining] is not {} rest)continue;
                    Q value=offer.Cost+rest;
                    if(next[c] is null||value<next[c]!.Value){next[c]=value;chosen[c]=(byte)(j+1);}
                }
            }
            choices[i]=chosen;tail=next;
        }
        var decisions=new Dictionary<string,Q>(StringComparer.Ordinal);
        bool feasible=tail[capacity] is not null;
        if(feasible)
        {
            int c=capacity;
            for(int i=0;i<p.Groups.Length;i++)
            {
                var offer=p.Groups[i][choices[i][c]-1];
                decisions.Add(Keys.Activity(offer.Activity),Q.One);for(int k=0;k<p.Capacities.Length;k++)c-=offer.Uses[k]*p.Strides[k];
            }
        }
        var proof=StudyVerifier.Evidence(study,"min-cost",feasible?"linked-capacity-plan":"linked-capacity-infeasibility",decisions,[]);
        var verdict=StudyVerifier.Verify(study,proof,ct);
        return new(verdict.Status,"exact-linked-capacity-dp",verdict,proof,[]);
    }
}
