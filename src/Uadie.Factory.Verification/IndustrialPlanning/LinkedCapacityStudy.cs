using WowDi.Research.Sparse;
namespace WowDi.IndustrialPlanning;

// A deliberately bounded multiple-choice integer resource profile.
// A material balance forces exactly one binary offer for each order.
internal sealed record LinkedOffer(string Activity,int[] Uses,Q Cost);
internal sealed record LinkedCapacityProfile(int[] Capacities,int[] Strides,int[] Divisors,int StateCount,LinkedOffer[][] Groups)
{
    internal static LinkedCapacityProfile Read(StudyData d)
    {
        var p=d.Planning;
        Admission.Require(p is not null&&p.LinkedCapacityProof!=false&&p.Capacities is {Length:>=1 and <=4}&&
            (p.Budgets?.Length??0)==0&&(p.Metrics?.Length??0)==0&&
            (d.Lots?.Length??0)==0&&d.TraceLots!=true&&d.Orders.Length is >0 and <=2048&&
            p.Activities.Length<=16384,"Unsupported linked capacity profile.");
        var caps=p!.Capacities!;
        var capacities=new int[caps.Length];var strides=new int[caps.Length];var divisors=new int[caps.Length];int states=1;
        bool reduce=p.ReduceLinkedCapacity==true||p.LinkedCapacityProof is null;
        var resources=new Dictionary<string,int>(StringComparer.Ordinal);
        for(int i=0;i<caps.Length;i++)
        {
            var cap=caps[i];
            Admission.Require(cap.Limit.IsInteger&&cap.Limit>=0&&cap.Limit<=(reduce?1000000000:10000),"Linked capacity exceeds admitted integer range.");
            capacities[i]=(int)cap.Limit.N;
            resources.Add(Keys.Resource(cap.Resource,cap.Day),i);
        }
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
                (a.Uses?.Length??0)<=caps.Length,"Linked capacity requires binary single-output offers with declared costs.");
            string row=Keys.Material(a.Flows[0]);
            Admission.Require(groups.ContainsKey(row)&&a.Flows[0].Amount==quantities[row],"Offer does not supply exactly one declared order.");
            var uses=new int[caps.Length];var seen=new HashSet<int>();
            foreach(var u in a.Uses??[])
            {
                Admission.Require(resources.TryGetValue(Keys.Resource(u.Resource,u.Day),out int k)&&
                    caps[k].Unit==u.Unit&&seen.Add(k)&&u.Amount.IsInteger&&u.Amount>0&&u.Amount<=1000000000,
                    "Linked use requires unique exact integer resource coefficients.");
                uses[k]=(int)u.Amount.N;
            }
            groups[row].Add(new(a.Id,uses,a.Costs!.Values.Aggregate(Q.Zero,(x,y)=>x+y)));
        }
        var result=groups.Values.Select(g=>g.ToArray()).ToArray();
        Admission.Require(result.All(g=>g.Length is >0 and <=8),"Linked capacity requires 1..8 offers per order.");
        for(int k=0;k<caps.Length;k++)
        {
            int divisor=1;
            if(reduce)
            {
                // All attainable uses are multiples of the row GCD. Also,
                // exactly one offer per group bounds total attainable use.
                int g=0;long maximum=0;
                foreach(var group in result)
                {
                    int largest=0;
                    foreach(var offer in group)
                    {
                        int v=offer.Uses[k];g=Gcd(g,v);largest=Math.Max(largest,v);
                    }
                    maximum+=largest;
                }
                divisor=g==0?1:g;
                capacities[k]=(int)(Math.Min((long)capacities[k],maximum)/divisor);
                foreach(var group in result)foreach(var offer in group)offer.Uses[k]/=divisor;
            }
            divisors[k]=divisor;strides[k]=states;
            Admission.Require(capacities[k]<=10000&&states<=5000000/(capacities[k]+1),"Linked capacity state budget.");
            states*=capacities[k]+1;
        }
        Admission.Require(
            (long)p.Activities.Length*states<=5000000,"Linked capacity state/transition budget.");
        return new(capacities,strides,divisors,states,result);
    }

    // Probe only admitted original data, without changing the source bytes.
    // A failed structural or work-budget check leaves the generic path intact.
    internal static LinkedCapacityProfile? Discover(StudyData d)
    {
        if(d.Planning is not {LinkedCapacityProof:null,Capacities:{Length:>=1 and <=4}}||
            d.Orders.Length>2048||d.Planning.Activities.Length>16384)return null;
        try{return Read(d);}catch(StudyException){return null;}
    }

    private static int Gcd(int a,int b)
    {
        while(b!=0){int t=a%b;a=b;b=t;}
        return a;
    }

    internal static StudyVerdict Replay(IndustrialStudy study,StudyEvidence proof,CancellationToken ct)
        =>ReplayCore(study,proof,Read(study.Data),0,null,0,null,ct);

    // Same source-derived exact recurrence for cold replay and cache revalidation.
    internal static Dictionary<int,Q> Advance(LinkedCapacityProfile profile,int start,int end,
        Dictionary<int,Q> frontier,ref long transitions,Action<int,Dictionary<int,Q>,long>? observe,CancellationToken ct)
    {
        for(int i=start;i<end;i++)
        {
            ct.ThrowIfCancellationRequested();
            var group=profile.Groups[i];var next=new Dictionary<int,Q>();
            foreach(var (used,cost) in frontier)
                foreach(var offer in group)
                {
                    ct.ThrowIfCancellationRequested();transitions++;
                    int total=used;bool fits=true;
                    for(int k=0;k<profile.Capacities.Length;k++)
                    {
                        int coordinate=(used/profile.Strides[k])%(profile.Capacities[k]+1);
                        if(offer.Uses[k]>profile.Capacities[k]-coordinate){fits=false;break;}
                        total+=offer.Uses[k]*profile.Strides[k];
                    }
                    if(!fits)continue;
                    Q value=cost+offer.Cost;
                    if(!next.TryGetValue(total,out var previous)||value<previous)next[total]=value;
                }
            frontier=next;
            observe?.Invoke(i+1,frontier,transitions);
        }
        return frontier;
    }

    internal static StudyVerdict ReplayCore(IndustrialStudy study,StudyEvidence proof,LinkedCapacityProfile profile,
        int start,Dictionary<int,Q>? initial,long priorTransitions,Action<int,Dictionary<int,Q>,long>? observe,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var d=study.Data;
        Admission.Require(proof.Schema==StudyVerifier.EvidenceVersion&&proof.SourceSha256==study.SourceSha256&&
            proof.TenantId==d.TenantId&&proof.ModelId==d.ModelId&&proof.RevisionId==d.RevisionId&&
            study.Readiness.CanOptimizeCost&&proof.Goal=="min-cost"&&proof.Decisions is not null&&
            proof.Multipliers is {Count:0}&&proof.Branches is null&&proof.Components is null&&
            proof.Witness is "linked-capacity-plan" or "linked-capacity-infeasibility","Invalid linked capacity proof.");
        bool infeasible=proof.Witness=="linked-capacity-infeasibility";
        Admission.Require(!infeasible||proof.Decisions!.Count==0,"Infeasible linked proof has decisions.");
        // Forward exact-use frontier. Only the verifier's own in-process
        // snapshot can supply an initial frontier; wire proofs cannot do so.
        var frontier=initial is null?new Dictionary<int,Q>{{0,Q.Zero}}:new Dictionary<int,Q>(initial);
        long transitions=priorTransitions;
        observe?.Invoke(start,frontier,transitions);
        frontier=Advance(profile,start,profile.Groups.Length,frontier,ref transitions,observe,ct);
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
