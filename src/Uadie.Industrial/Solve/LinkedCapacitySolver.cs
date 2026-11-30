using WowDi.Research.Sparse;
namespace WowDi.IndustrialPlanning;

internal static class LinkedCapacitySolver
{
    internal static StudyRun Solve(IndustrialStudy study,CancellationToken ct)
        =>SolveCore(study,LinkedCapacityProfile.Read(study.Data),null,null,0,null,ct).Run;

    internal static LinkedSolverReplay SolveCore(IndustrialStudy study,LinkedCapacityProfile p,
        Q?[]? cachedTail,byte[][]? cachedChoices,int reusedGroups,
        Action<int,Q?[],byte[][]>? observe,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        int capacity=p.StateCount-1;
        int start=p.Groups.Length-reusedGroups;
        long reused=0,executed=0;
        // Backward remaining-capacity DP, storing one chosen offer per state.
        // The independent verifier instead builds a forward exact-use frontier.
        Q?[] tail=cachedTail??new Q?[capacity+1];
        if(cachedTail is null)Array.Fill(tail,Q.Zero);
        var choices=new byte[p.Groups.Length][];
        if(cachedChoices is not null)
        {
            Array.Copy(cachedChoices,0,choices,start,reusedGroups);
            for(int i=start;i<p.Groups.Length;i++)reused+=(long)p.StateCount*p.Groups[i].Length;
        }
        for(int i=start-1;i>=0;i--)
        {
            ct.ThrowIfCancellationRequested();
            var next=new Q?[capacity+1];var chosen=new byte[capacity+1];
            var group=p.Groups[i];executed+=(long)p.StateCount*group.Length;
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
            observe?.Invoke(i,tail,choices);
        }
        var decisions=new Dictionary<string,Q>(StringComparer.Ordinal);
        bool feasible=tail[capacity] is not null;
        if(feasible)
        {
            int c=capacity;
            for(int i=0;i<p.Groups.Length;i++)
            {
                int choice=choices[i][c]-1;
                Admission.Require(choice>=0&&choice<p.Groups[i].Length,"Invalid cached choice.");
                var offer=p.Groups[i][choice];
                for(int k=0;k<p.Capacities.Length;k++)
                    Admission.Require(offer.Uses[k]<=(c/p.Strides[k])%(p.Capacities[k]+1),"Invalid cached capacity.");
                decisions.Add(Keys.Activity(offer.Activity),Q.One);for(int k=0;k<p.Capacities.Length;k++)c-=offer.Uses[k]*p.Strides[k];
            }
        }
        var proof=StudyVerifier.Evidence(study,"min-cost",feasible?"linked-capacity-plan":"linked-capacity-infeasibility",decisions,[]);
        var verdict=StudyVerifier.Verify(study,proof,ct);
        return new(new(verdict.Status,"exact-linked-capacity-dp",verdict,proof,[]),reusedGroups,reused,executed);
    }
}
