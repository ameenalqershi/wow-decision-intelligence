using IndustrialGeneralMath;
using WowDi.Research.Sparse;
namespace AdvancedResearch.Blocks;
internal sealed record BlockBoundReceipt(string Status,Q? Bound,Q? Objective,Q[]? Point,long Assignments,long Work);
internal static class BlockBound
{
    internal const long MaxAssignments=2_000_000,MaxWork=10_000_000;
    internal const int MaxBlockAssignments=100_000,MaxBlockColumns=64;
    // Exact finite integer profile only. No inference from an interrupted enumeration.
    // The detector does not participate in verification or computing the local minima.
    internal static BlockBoundReceipt Evaluate(LinearModel m,BlockPlan plan,Q[] multipliers,CancellationToken ct)
    {
        long assignments=0,work=0;
        BlockBoundReceipt Decline()=>new("Declined",null,null,null,assignments,work);
        bool Tick(){ct.ThrowIfCancellationRequested();return ++work<=MaxWork;}
        if(BlockProof.Verify(m,plan,ct) is null||multipliers.Length!=m.Rows.Length)return Decline();
        try
        {
            Q sense=m.Maximize?-1:1,bound=sense*m.Offset;
            var costs=m.Variables.Select(v=>sense*v.Cost).ToArray();
            var blocks=Enumerable.Range(0,plan.BlockCount).Select(_=>new List<int>()).ToArray();
            var rows=Enumerable.Range(0,plan.BlockCount).Select(_=>new List<LinearRow>()).ToArray();
            var lo=new long[m.Variables.Length];var hi=new long[lo.Length];var point=new Q[lo.Length];
            for(int j=0;j<lo.Length;j++)
            {
                if(!Tick())return Decline();
                var v=m.Variables[j];if(!v.Integer||v.Lower is not {} l||v.Upper is not {} u)return Decline();
                var lb=l.Ceiling();var ub=u.Floor();
                if(lb<long.MinValue||ub>long.MaxValue||lb>ub||ub-lb>=MaxBlockAssignments)return Decline();
                lo[j]=(long)lb;hi[j]=(long)ub;blocks[plan.ColumnOwner[j]].Add(j);
            }
            for(int i=0;i<m.Rows.Length;i++)
            {
                if(!Tick())return Decline();
                Q y=multipliers[i];var r=m.Rows[i];
                if(plan.RowOwner[i]>=0)
                {
                    if(y!=0)return Decline();
                    rows[plan.RowOwner[i]].Add(r);continue;
                }
                if(y==0)continue;
                var side=y.Sign>0?r.Lower:r.Upper;if(side is null)return Decline();
                bound+=y*side.Value;
                foreach(var (j,a) in r.Terms){if(!Tick())return Decline();costs[j]-=y*a;}
            }
            var values=new Q[lo.Length];
            for(int b=0;b<blocks.Length;b++)
            {
                if(!Tick())return Decline();
                var cols=blocks[b];if(cols.Count>MaxBlockColumns)return Decline();
                long count=1;
                foreach(int j in cols){long width=hi[j]-lo[j]+1;if(count>MaxBlockAssignments/width)return Decline();count*=width;values[j]=lo[j];}
                if(assignments+count>MaxAssignments)return Decline();
                Q? best=null;var bestValues=new Q[cols.Count];
                for(long k=0;k<count;k++)
                {
                    if(!Tick())return Decline();assignments++;
                    bool feasible=true;
                    foreach(var r in rows[b])
                    {
                        if(!Tick())return Decline();Q z=0;
                        foreach(var (j,a) in r.Terms){if(!Tick())return Decline();z+=a*values[j];}
                        if(r.Lower is {} l&&z<l||r.Upper is {} u&&z>u){feasible=false;break;}
                    }
                    if(feasible)
                    {
                        Q z=0;foreach(int j in cols){if(!Tick())return Decline();z+=costs[j]*values[j];}
                        if(best is null||z<best.Value){best=z;for(int q=0;q<cols.Count;q++)bestValues[q]=values[cols[q]];}
                    }
                    if(k+1==count)break;
                    // Mixed radix increment, no long overflow: compare before increment.
                    foreach(int j in cols)
                    {
                        if(!Tick())return Decline();
                        if(values[j]<(Q)hi[j]){values[j]+=1;break;}
                        values[j]=lo[j];
                    }
                }
                if(best is null)return Decline(); // no local infeasibility certificate in this profile
                bound+=best.Value;for(int j=0;j<cols.Count;j++)point[cols[j]]=bestValues[j];
            }
            if(m.Maximize)bound=-bound;
            var primal=ExactLinear.Check(m,point,null);
            if(primal.Status!=Verdict.VerifiedFeasible||primal.Objective is not {} objective)
                return new("BoundOnly",bound,null,null,assignments,work);
            if(m.Maximize?objective>bound:objective<bound)return Decline();
            return new(objective==bound?"ProvenOptimal":"CertifiedGap",bound,objective,point,assignments,work);
        }
        catch(OverflowException){return Decline();}
    }
}
