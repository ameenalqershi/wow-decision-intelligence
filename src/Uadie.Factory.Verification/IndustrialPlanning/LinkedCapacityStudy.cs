using WowDi.Research.Sparse;
namespace WowDi.IndustrialPlanning;

// A deliberately bounded multiple-choice integer resource profile.
// A material balance forces exactly one binary offer for each order.
internal sealed record LinkedOffer(string Activity,int Use,Q Cost);
internal sealed record LinkedCapacityProfile(int Capacity,LinkedOffer[][] Groups)
{
    internal static LinkedCapacityProfile Read(StudyData d)
    {
        var p=d.Planning;
        Admission.Require(p is not null&&p.LinkedCapacityProof==true&&p.Capacities is {Length:1}&&
            (p.Budgets?.Length??0)==0&&(p.Metrics?.Length??0)==0&&
            (d.Lots?.Length??0)==0&&d.TraceLots!=true&&d.Orders.Length is >0 and <=2048&&
            p.Activities.Length<=16384,"Unsupported linked capacity profile.");
        var cap=p!.Capacities![0];
        Admission.Require(cap.Limit.IsInteger&&cap.Limit>=0&&cap.Limit<=10000,"Linked capacity must be integer in 0..10000.");
        int capacity=(int)cap.Limit.N;
        var groups=new Dictionary<string,List<LinkedOffer>>(StringComparer.Ordinal);
        var quantities=new Dictionary<string,Q>(StringComparer.Ordinal);
        foreach(var o in d.Orders)
        {
            string row=Keys.Material(o);
            Admission.Require(o.Quantity>0&&o.ShortfallPenalty is null&&o.Lot is null&&o.EligibleLots is null&&
                groups.TryAdd(row,[]),"Linked capacity requires distinct mandatory positive order rows.");
            quantities.Add(row,o.Quantity);
        }
        foreach(var a in p.Activities)
        {
            Admission.Require(a.Kind is "purchase" or "production"&&a.Integer&&a.Minimum==0&&a.Maximum==1&&
                a.Flows.Length==1&&a.Flows[0].Amount>0&&a.Costs is not null&&
                (a.Uses?.Length??0)<=1,"Linked capacity requires binary single-output offers with declared costs.");
            string row=Keys.Material(a.Flows[0]);
            Admission.Require(groups.ContainsKey(row)&&a.Flows[0].Amount==quantities[row],"Offer does not supply exactly one declared order.");
            Q use=0;
            if(a.Uses is {Length:1})
            {
                var u=a.Uses[0];
                Admission.Require(u.Resource==cap.Resource&&u.Day==cap.Day&&u.Unit==cap.Unit&&
                    u.Amount.IsInteger&&u.Amount<=1000000000,"Linked use must be an exact integer in the shared resource.");
                use=u.Amount;
            }
            groups[row].Add(new(a.Id,(int)use.N,a.Costs!.Values.Aggregate(Q.Zero,(x,y)=>x+y)));
        }
        var result=groups.Values.Select(g=>g.ToArray()).ToArray();
        Admission.Require(result.All(g=>g.Length is >0 and <=8)&&
            (long)p.Activities.Length*(capacity+1)<=5000000,"Linked capacity state/transition budget.");
        return new(capacity,result);
    }

    internal static StudyVerdict Replay(IndustrialStudy study,StudyEvidence proof,CancellationToken ct)
    {
        var profile=Read(study.Data);
        Admission.Require(proof.Goal=="min-cost"&&proof.Multipliers.Count==0&&proof.Branches is null,"Invalid linked capacity proof.");
        bool infeasible=proof.Witness=="linked-capacity-infeasibility";
        Admission.Require(!infeasible||proof.Decisions.Count==0,"Infeasible linked proof has decisions.");
        // Source-side independent forward exact-use frontier. Every attainable
        // resource total retains its least cost. No producer table is trusted.
        var frontier=new Dictionary<int,Q>{{0,Q.Zero}};long transitions=0;
        foreach(var group in profile.Groups)
        {
            ct.ThrowIfCancellationRequested();
            var next=new Dictionary<int,Q>();
            foreach(var (used,cost) in frontier)
                foreach(var offer in group)
                {
                    ct.ThrowIfCancellationRequested();transitions++;
                    if(offer.Use>profile.Capacity-used)continue;
                    int total=used+offer.Use;Q value=cost+offer.Cost;
                    if(!next.TryGetValue(total,out var previous)||value<previous)next[total]=value;
                }
            frontier=next;
        }
        if(infeasible)
        {
            Admission.Require(frontier.Count==0,"Linked capacity model has a feasible selection.");
            return new("ProvenInfeasible",ProofKind:"exact-linked-capacity-dp",CheckedAssignments:transitions);
        }
        Admission.Require(frontier.Count>0,"Linked capacity model is infeasible.");
        Q optimum=frontier.Values.Min();
        var result=StudyVerifier.Verify(study,proof with{Witness="plan"},ct);
        Admission.Require(result.Objective==optimum,"Linked capacity incumbent is not optimal.");
        return result with{Status="ProvenOptimal",LowerBound=optimum,AbsoluteGap=Q.Zero,
            ProofKind="exact-linked-capacity-dp",CheckedAssignments=transitions};
    }
}
