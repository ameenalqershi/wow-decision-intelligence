using ScaleBench;
using WowDi.Research.Sparse;

namespace WowDi.Research.Engine.General;

/// <summary>Generic structure detection and Lagrangian decomposition for the general engine (phase 9). Nothing here knows
/// a sector or a problem name: it looks for a family of rules (one rule id of the spec) whose removal splits the compiled
/// model into many independent blocks of columns. Those rules are dualised with non-negative multipliers; each block is
/// solved on its own; a fix-and-optimise step turns block decisions into a complete plan, which is verified exactly on the
/// ORIGINAL compiled model. The Lagrangian bound is the sum of the block solvers' dual bounds (solver-reported, labelled
/// as such: blocks are not exactly certified).</summary>
public static class GeneralDecomposition
{
    public sealed record Structure(string CouplingRule,int Blocks,int LargestBlock,int CouplingRows);
    public sealed record Outcome(Q[]? Plan,Q? Objective,double? Bound,int Iterations,Structure Structure,string Note);

    /// <summary>The rule family whose removal yields the most blocks (at least 3, none larger than half the columns).</summary>
    public static (Structure S,int[] Comp,int[] Coupling)? Detect(CompiledModel cm)
    {
        var m=cm.Model;(Structure,int[],int[])? best=null;
        foreach(var rule in cm.Rows.Where(r=>r.Kind=="hard").Select(r=>r.RuleId).Distinct())
        {
            var uf=Enumerable.Range(0,m.Columns).ToArray();
            int Find(int a){while(uf[a]!=a){uf[a]=uf[uf[a]];a=uf[a];}return a;}
            var coupling=new List<int>();
            for(int i=0;i<m.Rows;i++)
            {
                if(cm.Rows[i].RuleId==rule){coupling.Add(i);continue;}
                int s=m.RowStart[i],e=m.RowStart[i+1];if(e-s<2)continue;var r0=Find(m.ColIndex[s]);
                for(int k=s+1;k<e;k++){var r1=Find(m.ColIndex[k]);if(r1!=r0)uf[r1]=r0;}
            }
            // dualised rows must be one-sided (multipliers >= 0)
            if(coupling.Any(i=>m.RowLower[i]>=0&&m.RowUpper[i]>=0))continue;
            var comp=Enumerable.Range(0,m.Columns).Select(Find).ToArray();
            var sizes=comp.GroupBy(c=>c).Select(g=>g.Count()).ToList();
            if(sizes.Count<3||sizes.Max()>m.Columns/2)continue;
            if(best is null||sizes.Count>best.Value.Item1.Blocks)best=(new Structure(rule,sizes.Count,sizes.Max(),coupling.Count),comp,coupling.ToArray());
        }
        return best;
    }

    public static Outcome? Solve(CompiledModel cm,double seconds)
    {
        var det=Detect(cm);if(det is null)return null;
        var (st,comp,coupling)=det.Value;var m=cm.Model;var sw=System.Diagnostics.Stopwatch.StartNew();
        // canonical coupling rows: a·x <= h  (a >= row becomes -a·x <= -l)
        var sign=coupling.Select(i=>m.RowUpper[i]>=0?1:-1).ToArray();
        var rhs=coupling.Select((i,k)=>(sign[k]>0?m.Pool[m.RowUpper[i]]:-m.Pool[m.RowLower[i]]).ToDouble()).ToArray();
        var blocks=comp.Select((c,j)=>(c,j)).GroupBy(z=>z.c).Select(g=>g.Select(z=>z.j).ToArray()).ToArray();
        var inBlock=new int[m.Columns];var local=new int[m.Columns];
        for(int b=0;b<blocks.Length;b++)for(int k=0;k<blocks[b].Length;k++){inBlock[blocks[b][k]]=b;local[blocks[b][k]]=k;}
        var blockRows=new List<int>[blocks.Length];for(int b=0;b<blocks.Length;b++)blockRows[b]=[];
        var isCoupling=new bool[m.Rows];foreach(var i in coupling)isCoupling[i]=true;
        for(int i=0;i<m.Rows;i++)if(!isCoupling[i]&&m.RowStart[i+1]>m.RowStart[i])blockRows[inBlock[m.ColIndex[m.RowStart[i]]]].Add(i);
        var cost=Enumerable.Range(0,m.Columns).Select(j=>m.Objective[j]>=0?m.Pool[m.Objective[j]].ToDouble():0).ToArray();
        Q? Lo(int j)=>m.ColLower[j]>=0?m.Pool[m.ColLower[j]]:null;Q? Hi(int j)=>m.ColUpper[j]>=0?m.Pool[m.ColUpper[j]]:null;
        var lam=new double[coupling.Length];var x=new double[m.Columns];
        double bestBound=double.NegativeInfinity;Q[]? bestPlan=null;Q? bestObj=null;int it=0;double ub=double.PositiveInfinity;
        double offset=m.ObjectiveOffset>=0?m.Pool[m.ObjectiveOffset].ToDouble():0;
        while(sw.Elapsed.TotalSeconds<0.8*seconds&&it<200)
        {
            it++;
            // reduced costs c + λ·A
            var rc=(double[])cost.Clone();
            for(int k=0;k<coupling.Length;k++){var i=coupling[k];if(lam[k]==0)continue;for(int e=m.RowStart[i];e<m.RowStart[i+1];e++)rc[m.ColIndex[e]]+=lam[k]*sign[k]*m.Pool[m.ValueIndex[e]].ToDouble();}
            double L=offset-lam.Select((l,k)=>l*rhs[k]).Sum();bool valid=true;
            for(int b=0;b<blocks.Length;b++)
            {
                var sb=new SparseBuilder("block",false);
                foreach(var j in blocks[b])sb.AddColumn(Lo(j),Hi(j),m.Integer[j],Q.FromDouble(Math.Round(rc[j],9)));
                foreach(var i in blockRows[b])
                {
                    int s=m.RowStart[i],e=m.RowStart[i+1];var cols=new int[e-s];var vals=new Q[e-s];
                    for(int k=s;k<e;k++){cols[k-s]=local[m.ColIndex[k]];vals[k-s]=m.Pool[m.ValueIndex[k]];}
                    sb.AddRow(cols,vals,m.RowLower[i]>=0?m.Pool[m.RowLower[i]]:null,m.RowUpper[i]>=0?m.Pool[m.RowUpper[i]]:null);
                }
                var r=HighsBridge.Solve(sb.Build(),false,Math.Max(0.2,seconds/20),1);
                if(r.X is null){valid=false;break;}
                for(int k=0;k<blocks[b].Length;k++)x[blocks[b][k]]=r.X[k];
                L+=r.DualBound??r.Objective??double.NaN;if(r.Status!="kOptimal")valid=false;
            }
            if(valid&&double.IsFinite(L))bestBound=Math.Max(bestBound,L);
            // primal: fix the binary decisions of the block solutions (union with the best plan's), optimise the rest
            if(it%5==1||it<=3)
            {
                Q[]? plan=null;
                foreach(var frac in new[]{1.0,0.7,0.4,0.0})
                {
                    if(sw.Elapsed.TotalSeconds>0.9*seconds&&bestPlan is not null)break;
                    plan=FixAndOptimise(m,x,bestPlan,rc,frac,Math.Max(0.5,seconds/10));if(plan is not null&&SparseVerifier.Check(m,plan).ExactFeasible)break;plan=null;
                }
                if(plan is not null){var c=SparseVerifier.Check(m,plan);if(c.ExactFeasible&&(bestObj is null||c.Objective<bestObj)){bestObj=c.Objective;bestPlan=plan;ub=c.Objective.ToDouble();}}
            }
            // subgradient step (Polyak with the best upper bound, or 5% above the bound when none yet)
            var g=new double[coupling.Length];double norm=0;
            for(int k=0;k<coupling.Length;k++){var i=coupling[k];double ax=0;for(int e=m.RowStart[i];e<m.RowStart[i+1];e++)ax+=sign[k]*m.Pool[m.ValueIndex[e]].ToDouble()*x[m.ColIndex[e]];g[k]=ax-rhs[k];norm+=g[k]*g[k];}
            if(norm<1e-12)break;
            var target=double.IsFinite(ub)?ub:(double.IsFinite(bestBound)?bestBound*1.05+1:L+1);
            var step=Math.Max(1e-9,(target-(valid?L:bestBound)))/norm*(it<20?1.0:0.5);
            for(int k=0;k<coupling.Length;k++)lam[k]=Math.Max(0,lam[k]+step*g[k]);
        }
        return new(bestPlan,bestObj,double.IsFinite(bestBound)?bestBound:null,it,st,
            $"Lagrangian over rule '{st.CouplingRule}' ({st.Blocks} blocks, {st.CouplingRows} dualised rows); bound = sum of block solvers' dual bounds (solver-reported)");
    }

    /// <summary>Binary columns at 1 in the block solution (or in the previous best plan) stay free; of the binaries at 0 in
    /// both, the fraction <paramref name="frac"/> with the highest Lagrangian reduced cost (the most expensive to open) is fixed
    /// to 0; the reduced MIP is solved on the ORIGINAL rows. Returns a candidate (integers rounded) for exact verification.</summary>
    static Q[]? FixAndOptimise(SparseModel m,double[] x,Q[]? prev,double[] rc,double frac,double seconds)
    {
        var sb=new SparseBuilder("fix",false);
        var closed=Enumerable.Range(0,m.Columns).Where(j=>m.Integer[j]&&m.ColLower[j]>=0&&m.Pool[m.ColLower[j]]==Q.Zero&&m.ColUpper[j]>=0&&m.Pool[m.ColUpper[j]]==Q.One
            &&x[j]<0.5&&(prev is null||prev[j]==Q.Zero)).OrderByDescending(j=>rc[j]).ToList();
        var fix=new HashSet<int>(closed.Take((int)Math.Round(frac*closed.Count)));
        for(int j=0;j<m.Columns;j++)
        {
            Q? lo=m.ColLower[j]>=0?m.Pool[m.ColLower[j]]:null;Q? hi=m.ColUpper[j]>=0?m.Pool[m.ColUpper[j]]:null;
            if(fix.Contains(j))hi=Q.Zero;
            sb.AddColumn(lo,hi,m.Integer[j],m.Objective[j]>=0?m.Pool[m.Objective[j]]:Q.Zero);
        }
        for(int i=0;i<m.Rows;i++)
        {
            int s=m.RowStart[i],e=m.RowStart[i+1];var cols=new int[e-s];var vals=new Q[e-s];
            for(int k=s;k<e;k++){cols[k-s]=m.ColIndex[k];vals[k-s]=m.Pool[m.ValueIndex[k]];}
            sb.AddRow(cols,vals,m.RowLower[i]>=0?m.Pool[m.RowLower[i]]:null,m.RowUpper[i]>=0?m.Pool[m.RowUpper[i]]:null);
        }
        var r=HighsBridge.Solve(sb.Build(),false,seconds,1);
        if(r.X is null)return null;
        return r.X.Select((v,j)=>m.Integer[j]?Q.Of((long)Math.Round(v)):Q.FromDouble(v)).ToArray();
    }
}
