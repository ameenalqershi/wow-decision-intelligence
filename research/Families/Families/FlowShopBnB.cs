namespace WowDi.Research.Families;

/// <summary>Exact depth-first branch and bound for Fm|prmu|Cmax (forward branching on the next job). Node bound = max of
/// (a) one-machine bounds: machine i is free at C_i, must still process all remaining work, then the smallest tail;
/// (b) two-machine bounds with time lags (Johnson-Mitten) for every machine pair, started at the prefix completion
/// times. Both are relaxations of the remaining subproblem, so pruning nodes whose bound is &gt;= the incumbent never
/// discards a strictly better schedule. A run that exhausts the tree proves the incumbent optimal. Node/time limits make
/// the outcome "not proven" (never a claim).</summary>
public static class FlowShopBnB
{
    public sealed record Result(bool Proven,long Best,int[] Permutation,long Nodes,double Seconds,long RootBound);

    public static Result Solve(FlowShop f,int[] incumbent,long incumbentMakespan,TimeSpan limit,long maxNodes=long.MaxValue)
    {
        var sw=System.Diagnostics.Stopwatch.StartNew();int n=f.Jobs,m=f.Machines;
        var tail=new long[m,n];for(int j=0;j<n;j++){long t=0;for(int i=m-1;i>=0;i--){tail[i,j]=t;t+=f.P[i][j];}}
        var lag=new long[m,m,n];for(int u=0;u<m;u++)for(int v=u+1;v<m;v++)for(int j=0;j<n;j++){long l=0;for(int k=u+1;k<v;k++)l+=f.P[k][j];lag[u,v,j]=l;}
        // Johnson orders per pair are fixed (independent of the prefix): precompute once over all jobs, filter at nodes
        var pairOrder=new int[m,m][];
        for(int u=0;u<m;u++)for(int v=u+1;v<m;v++)
        {
            var o=Enumerable.Range(0,n).Select(j=>(j,A:f.P[u][j]+lag[u,v,j],B:f.P[v][j]+lag[u,v,j])).ToArray();
            pairOrder[u,v]=o.Where(x=>x.A<=x.B).OrderBy(x=>x.A).ThenBy(x=>x.j).Concat(o.Where(x=>x.A>x.B).OrderByDescending(x=>x.B).ThenBy(x=>x.j)).Select(x=>x.j).ToArray();
        }
        long best=incumbentMakespan;var bestPerm=(int[])incumbent.Clone();long nodes=0;bool aborted=false;
        var used=new bool[n];var prefix=new int[n];
        var cStack=new long[n+1,m];   // completion times after each prefix length
        long Bound(int depth)
        {
            long lb=0;
            for(int i=0;i<m;i++)
            {
                long rest=0,minTail=long.MaxValue;
                for(int j=0;j<n;j++)if(!used[j]){rest+=f.P[i][j];minTail=Math.Min(minTail,tail[i,j]);}
                lb=Math.Max(lb,cStack[depth,i]+rest+minTail);
            }
            for(int u=0;u<m;u++)for(int v=u+1;v<m;v++)
            {
                long c1=cStack[depth,u],c2=cStack[depth,v],minTail=long.MaxValue;
                foreach(var j in pairOrder[u,v]){if(used[j])continue;c1+=f.P[u][j];c2=Math.Max(c2,c1+lag[u,v,j])+f.P[v][j];minTail=Math.Min(minTail,tail[v,j]);}
                lb=Math.Max(lb,c2+minTail);
            }
            return lb;
        }
        long root=Bound(0);
        void Dfs(int depth)
        {
            if(aborted)return;
            if(++nodes>maxNodes||(nodes&4095)==0&&sw.Elapsed>limit){aborted=true;return;}
            if(depth==n){var c=cStack[n,m-1];if(c<best){best=c;bestPerm=(int[])prefix.Clone();}return;}
            // children ordered by their bound (best first)
            var kids=new List<(long Lb,int J)>();
            for(int j=0;j<n;j++)
            {
                if(used[j])continue;
                long t=0;for(int i=0;i<m;i++){t=Math.Max(cStack[depth,i],t)+f.P[i][j];cStack[depth+1,i]=t;}
                used[j]=true;var lb=depth+1==n?cStack[depth+1,m-1]:Bound(depth+1);used[j]=false;
                if(lb<best)kids.Add((lb,j));
            }
            kids.Sort((a,b)=>a.Lb!=b.Lb?a.Lb.CompareTo(b.Lb):a.J.CompareTo(b.J));
            foreach(var (lb,j) in kids)
            {
                if(lb>=best)break;
                long t=0;for(int i=0;i<m;i++){t=Math.Max(cStack[depth,i],t)+f.P[i][j];cStack[depth+1,i]=t;}
                used[j]=true;prefix[depth]=j;Dfs(depth+1);used[j]=false;
                if(aborted)return;
            }
        }
        if(root<best)Dfs(0);
        return new(!aborted,best,bestPerm,nodes,sw.Elapsed.TotalSeconds,root);
    }
}
