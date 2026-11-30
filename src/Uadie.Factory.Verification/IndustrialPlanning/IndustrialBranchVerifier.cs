using WowDi.Research.Sparse;
namespace WowDi.IndustrialPlanning;

public sealed record IndustrialBranchNode(string Kind,string? Activity=null,Q? Cut=null,Dictionary<string,Q>? Multipliers=null);

// Source-side coverage and dual replay, no compiled matrix or native solver.
internal static class IndustrialBranchVerifier
{
    internal const int NodeLimit=511;
    internal const int DepthLimit=48;
    internal static bool Admit(StudyData d)=>d.Planning is {} p&&p.Activities.Length is >0 and <=256&&
        p.Activities.Any(a=>a.Integer)&&d.Orders.Length<=256&&(p.Capacities?.Length??0)<=256&&
        (p.Budgets?.Length??0)<=64&&(long)(p.Metrics?.Length??0)*p.Activities.Length<=8192&&p.Activities.Sum(a=>(long)a.Flows.Length+(a.Uses?.Length??0)+(a.Costs?.Count??0))<=8192;
    internal static StudyVerdict Replay(IndustrialStudy study,StudyEvidence proof,CancellationToken ct)
    {
        var d=study.Data;var nodes=proof.Branches;
        Admission.Require(Admit(d)&&(proof.Goal is "min-cost" or "min-net-cost"||proof.Goal.StartsWith("min-metric:",StringComparison.Ordinal))&&proof.Multipliers.Count==0&&nodes is {Length:>0 and <=NodeLimit},"Invalid branch certificate profile.");
        bool infeasible=proof.Witness=="branch-infeasibility";
        Admission.Require(!infeasible||proof.Decisions.Count==0,"Infeasible tree has an incumbent.");
        StudyVerdict? primal=infeasible?null:StudyVerifier.Verify(study,proof with{Witness="plan",Branches=null},ct);
        var stack=new Stack<(Activity[] Activities,int Depth)>();stack.Push((d.Planning!.Activities,0));
        foreach(var n in nodes!)
        {
            ct.ThrowIfCancellationRequested();
            if(n is null||!stack.TryPop(out var work)||work.Depth>DepthLimit)throw new StudyException("Invalid branch coverage.");
            if(n.Kind=="split")
            {
                int i=Array.FindIndex(work.Activities,a=>a.Id==n.Activity);
                if(i<0||n.Cut is not {} cut||!cut.IsInteger||n.Multipliers is not null)throw new StudyException("Invalid split.");
                var a=work.Activities[i];
                Admission.Require(a.Integer&&cut>=a.Minimum&&cut<a.Maximum,"Split must partition a nonempty integer domain.");
                var left=work.Activities.ToArray();var right=work.Activities.ToArray();
                left[i]=a with{Maximum=cut};right[i]=a with{Minimum=cut+1};
                stack.Push((right,work.Depth+1));stack.Push((left,work.Depth+1));continue;
            }
            if(n.Activity is not null||n.Cut is not null||n.Multipliers is null||n.Multipliers.Count>4096||
                n.Kind is not ("bound" or "infeasible")||infeasible&&n.Kind!="infeasible")throw new StudyException("Invalid branch leaf.");
            var local=IndustrialStudy.Read(StudyWire.Encode(d with{Planning=d.Planning with{Activities=work.Activities,LinkedCapacityProof=null,ReduceLinkedCapacity=null}}));
            var witness=StudyVerifier.Evidence(local,proof.Goal,n.Kind=="infeasible"?"infeasibility":"plan",[],n.Multipliers);
            var v=StudyVerifier.VerifyCore(local,witness,ct,n.Kind=="bound");
            if(n.Kind=="bound")Admission.Require(v.LowerBound is {} lower&&primal!.Objective is {} z&&lower>=z,"Branch bound does not prove incumbent optimal.");
        }
        Admission.Require(stack.Count==0,"Incomplete branch coverage.");
        return infeasible?new("ProvenInfeasible",ProofKind:"exact-integer-branch-tree",CheckedAssignments:nodes!.Length):
            primal! with{Status="ProvenOptimal",LowerBound=primal.Objective,AbsoluteGap=Q.Zero,ProofKind="exact-integer-branch-tree",CheckedAssignments=nodes!.Length};
    }
}
