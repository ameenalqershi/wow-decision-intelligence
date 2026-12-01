using System.Diagnostics;
using IndustrialGeneralMath;
using WowDi.Research.Sparse;

internal sealed record LinkingBlock(int[] Columns,int[] Rows,ConvergenceReceipt Proof);
internal sealed record LinkingReceipt(int[] LinkingRows,string[] Multipliers,string[] X,LinkingBlock[] Blocks);

internal static class LinkingProducer
{
    private sealed record Group(int[] Columns,int[] Rows);
    private static Group[] Partition(LinearModel m,int[] linking)
    {
        var excluded=linking.ToHashSet();int n=m.Variables.Length;
        var parent=Enumerable.Range(0,n).ToArray();
        int Root(int j){while(parent[j]!=j){parent[j]=parent[parent[j]];j=parent[j];}return j;}
        for(int i=0;i<m.Rows.Length;i++)
        {
            var row=m.Rows[i];if(excluded.Contains(i)||row.Terms.Length==0)continue;
            int a=row.Terms[0].Column;foreach(var (j,_) in row.Terms)parent[Root(j)]=Root(a);
        }
        var groups=Enumerable.Range(0,n).GroupBy(Root).ToArray();
        var rs=Enumerable.Range(0,m.Rows.Length).Where(i=>!excluded.Contains(i)&&m.Rows[i].Terms.Length>0).ToLookup(i=>Root(m.Rows[i].Terms[0].Column));
        return groups.Select(g=>new Group(g.ToArray(),rs[g.Key].ToArray())).ToArray();
    }
    internal static int[] Discover(LinearModel m)
    {
        if(m.Variables.Length>4096||m.Rows.Length>4096||m.Rows.Sum(r=>(long)r.Terms.Length)>100000)throw new NotSupportedException("linking profile");
        // Bounded separator search: try the highest-degree rows, deterministic tie by index.
        foreach(int i in Enumerable.Range(0,m.Rows.Length).Where(i=>m.Rows[i].Terms.Length>=4).OrderByDescending(i=>m.Rows[i].Terms.Length).ThenBy(i=>i).Take(8))
        {
            var g=Partition(m,[i]);if(g.Length>=2&&g.Length<=1024&&g.Max(x=>x.Columns.Length)*2<=m.Variables.Length)return [i];
        }
        throw new NotSupportedException("no qualifying separator");
    }
    internal static LinkingReceipt Produce(LinearModel m,int[] linking,Q[] multipliers,Q[]? incumbent=null,IndustrialUnified? solver=null)
    {
        var result=Build(m,linking,multipliers,incumbent,solver);
        LinkingVerifier.Check(m,result);
        return result;
    }
    internal static LinkingReceipt Search(LinearModel m,int row,int maxTrials=16)
    {
        if(row<0||row>=m.Rows.Length||maxTrials is <1 or >32)throw new NotSupportedException("search profile");
        var constraint=m.Rows[row];var solver=new IndustrialUnified(treeEnabled:true,pivotEnabled:true);
        var watch=Stopwatch.StartNew();Q y=0,step=1;Q? below=null,above=null;LinkingReceipt? best=null;Q? bestBound=null;
        for(int t=0;t<maxTrials;t++)
        {
            if(watch.Elapsed.TotalSeconds>12)break;
            var p=Build(m,[row],[y],null,solver);
            if(p.Blocks.Any(b=>b.Proof.Status!="ProvenOptimal"))throw new NotSupportedException("search requires exact local minimizers");
            var x=p.X.Select(v=>ExactToken.Parse(v,true)).ToArray();
            Q activity=0;foreach(var(j,a) in constraint.Terms)activity+=a*x[j];
            if(ExactLinear.Check(m,x,null).Status==Verdict.VerifiedFeasible)
            {
                var(z,b)=LinkingVerifier.Check(m,p);
                if(z==b)return p;
                if(best is null||(m.Maximize?b<bestBound:b>bestBound)){best=p;bestBound=b;}
            }
            // Subgradient sign: increasing y increases preferred row activity. For slack rows move toward zero.
            int direction=constraint.Upper is {} u&&activity>u?-1:
                constraint.Lower is {} l&&activity<l?1:y.Sign<0?1:y.Sign>0?-1:0;
            if(direction==0)break;
            if(direction>0)below=y;else above=y;
            Q next;
            if(below is {} a1&&above is {} a2)
            {
                if(a1>=a2)break;
                next=(a1+a2)/2;
            }
            else{next=y+direction*step;step*=2;}
            if(constraint.Lower is null&&next.Sign>0)next=0;
            if(constraint.Upper is null&&next.Sign<0)next=0;
            if(next==y)break;y=next;
        }
        if(best is not null)return best;
        throw new NotSupportedException("no certified linking incumbent");
    }
    internal static LinkingReceipt Build(LinearModel m,int[] linking,Q[] multipliers,Q[]? incumbent,IndustrialUnified? solver,Func<LinearModel,ConvergenceReceipt>? resolve=null)
    {
        if(m.Variables.Length is <1 or >4096||m.Rows.Length>4096||m.Rows.Sum(r=>(long)r.Terms.Length)>100000||
           linking.Length is <1 or >8||linking.Length!=multipliers.Length||
           !linking.SequenceEqual(linking.Distinct().Order())||linking.Any(i=>i<0||i>=m.Rows.Length))
            throw new NotSupportedException("linking profile");
        // Validate even if supplied incumbent is absent. No row may silently disappear.
        foreach(var row in m.Rows)if(row.Terms.Length==0&&(row.Lower is {} l&&l.Sign>0||row.Upper is {} u&&u.Sign<0))throw new NotSupportedException("constant contradiction");
        var cost=m.Variables.Select(v=>m.Maximize?-v.Cost:v.Cost).ToArray();
        for(int k=0;k<linking.Length;k++)
        {
            var row=m.Rows[linking[k]];Q y=multipliers[k];if(y.Sign==0)continue;
            if((y.Sign>0?row.Lower:row.Upper) is null)throw new NotSupportedException("missing multiplier side");
            foreach(var(j,a) in row.Terms)cost[j]-=y*a;
        }
        var groups=Partition(m,linking);
        if(groups.Length is <2 or >1024)throw new NotSupportedException("no decomposition");
        solver??=new IndustrialUnified(treeEnabled:true,pivotEnabled:true);
        var x=new Q[m.Variables.Length];var blocks=new List<LinkingBlock>();var watch=Stopwatch.StartNew();
        foreach(var g in groups)
        {
            if(watch.Elapsed.TotalSeconds>15)throw new NotSupportedException("linking soft deadline");
            var map=g.Columns.Select((j,k)=>(j,k)).ToDictionary(t=>t.j,t=>t.k);
            var sub=new LinearModel(false,0,g.Columns.Select(j=>m.Variables[j] with{Cost=cost[j]}).ToArray(),
                g.Rows.Select(i=>m.Rows[i] with{Terms=m.Rows[i].Terms.Select(t=>(map[t.Column],t.Value)).ToArray()}).ToArray());
            var r=resolve is null?solver.Decide(sub):resolve(sub);
            if(r.Status is not ("ProvenOptimal" or "CertifiedGap")||r.Bound is null)throw new NotSupportedException("local bound unavailable");
            IndustrialUnified.Replay(sub,r);
            foreach(var c in r.Components)
            {
                if(c.X is null)throw new InvalidOperationException("local witness");
                for(int j=0;j<c.Columns.Length;j++)x[g.Columns[c.Columns[j]]]=ExactToken.Parse(c.X[j],true);
            }
            blocks.Add(new(g.Columns,g.Rows,r));
        }
        var f=ExactLinear.Check(m,x,null);
        if(incumbent is not null)
        {
            var prior=ExactLinear.Check(m,incumbent,null);
            if(prior.Status!=Verdict.VerifiedFeasible)throw new InvalidOperationException("invalid provided incumbent");
            if(f.Status!=Verdict.VerifiedFeasible||(m.Maximize?prior.Objective>f.Objective:prior.Objective<f.Objective))x=incumbent.ToArray();
        }
        return new(linking,multipliers.Select(y=>y.ToString()).ToArray(),x.Select(v=>v.ToString()).ToArray(),blocks.ToArray());
    }
}
internal static class LinkingVerifier
{
    // Verify arbitrary disjoint partition rather than reusing producer's graph discovery.
    internal static (Q Objective,Q Bound) Check(LinearModel m,LinkingReceipt p)
    {
        if(m.Variables.Length is <1 or >4096||m.Rows.Length>4096||m.Rows.Sum(r=>(long)r.Terms.Length)>100000||
           p.LinkingRows.Length is <1 or >8||p.LinkingRows.Length!=p.Multipliers.Length||p.Blocks.Length is <2 or >1024||p.X.Length!=m.Variables.Length)
            throw new InvalidOperationException("linking dimensions");
        var x=p.X.Select(v=>ExactToken.Parse(v,true)).ToArray();var primal=ExactLinear.Check(m,x,null);
        if(primal.Status!=Verdict.VerifiedFeasible||primal.Objective is not {} objective)throw new InvalidOperationException("global incumbent");
        var coveredRows=new bool[m.Rows.Length];var coveredCols=new bool[m.Variables.Length];Q sense=m.Maximize?-1:1;
        Q constant=sense*m.Offset;var cost=m.Variables.Select(v=>sense*v.Cost).ToArray();
        for(int k=0;k<p.LinkingRows.Length;k++)
        {
            int i=p.LinkingRows[k];if(i<0||i>=coveredRows.Length||coveredRows[i])throw new InvalidOperationException("linking row identity");
            coveredRows[i]=true;var r=m.Rows[i];Q y=ExactToken.Parse(p.Multipliers[k],true);
            if(y.Sign==0)continue;
            if((y.Sign>0?r.Lower:r.Upper) is not {} side)throw new InvalidOperationException("multiplier side");
            constant+=y*side;
            foreach(var (j,a) in r.Terms)cost[j]-=a*y;
        }
        Q lower=constant;
        foreach(var b in p.Blocks)
        {
            if(b.Columns.Length==0||b.Proof.Linking is not null||!b.Columns.SequenceEqual(b.Columns.Order())||!b.Rows.SequenceEqual(b.Rows.Order()))throw new InvalidOperationException("block schema");
            var map=new Dictionary<int,int>();
            foreach(int j in b.Columns)
            {
                if(j<0||j>=coveredCols.Length||coveredCols[j])throw new InvalidOperationException("column coverage");
                coveredCols[j]=true;map.Add(j,map.Count);
            }
            var localRows=new List<LinearRow>();
            foreach(int i in b.Rows)
            {
                if(i<0||i>=coveredRows.Length||coveredRows[i])throw new InvalidOperationException("row coverage");
                coveredRows[i]=true;var r=m.Rows[i];var terms=new List<(int,Q)>();
                foreach(var(j,a) in r.Terms){if(!map.TryGetValue(j,out int local))throw new InvalidOperationException("cross-block row");terms.Add((local,a));}
                localRows.Add(r with{Terms=terms.ToArray()});
            }
            var sub=new LinearModel(false,Q.Zero,b.Columns.Select(j=>m.Variables[j] with{Cost=cost[j]}).ToArray(),localRows.ToArray());
            if(b.Proof.Status is not ("ProvenOptimal" or "CertifiedGap")||b.Proof.Bound is null)throw new InvalidOperationException("local assurance");
            IndustrialUnified.Replay(sub,b.Proof);
            lower+=ExactToken.Parse(b.Proof.Bound,true);
        }
        if(coveredCols.Any(c=>!c))throw new InvalidOperationException("missing column");
        for(int i=0;i<coveredRows.Length;i++)if(!coveredRows[i]&&m.Rows[i].Terms.Length!=0)throw new InvalidOperationException("missing local row");
        Q bound=sense*lower;
        if(m.Maximize?bound<objective:bound>objective)throw new InvalidOperationException("global bound contradiction");
        return(objective,bound);
    }
}
