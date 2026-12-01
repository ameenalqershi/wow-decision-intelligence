namespace WowDi.Research.Families;

/// <summary>Permutation flow shop (Fm|prmu|Cmax). p[i][j] = processing time of job j on machine i, integers.</summary>
public sealed class FlowShop
{
    public required string Name {get;init;}
    public required int Jobs {get;init;}
    public required int Machines {get;init;}
    public required int[][] P {get;init;}   // [machine][job]

    /// <summary>Taillard (1993) generator: Lehmer LCG (a=16807, m=2^31-1, Schrage factorisation), U[1,99],
    /// filled machine by machine. Reproduces the published instances from their time seeds.</summary>
    public static FlowShop Taillard(string name,int jobs,int machines,long seed)
    {
        var p=new int[machines][];
        for(int i=0;i<machines;i++){p[i]=new int[jobs];for(int j=0;j<jobs;j++)p[i][j]=Unif(ref seed,1,99);}
        return new(){Name=name,Jobs=jobs,Machines=machines,P=p};
    }
    private static int Unif(ref long seed,int low,int high)
    {
        const long m=2147483647,a=16807,b=127773,c=2836;
        long k=seed/b;seed=a*(seed%b)-k*c;if(seed<0)seed+=m;
        double u=seed/(double)m;return low+(int)Math.Floor(u*(high-low+1));
    }

    public static FlowShop Random(string name,int jobs,int machines,int seed,int maxP=99)
    {
        var r=new Random(seed);var p=new int[machines][];
        for(int i=0;i<machines;i++){p[i]=new int[jobs];for(int j=0;j<jobs;j++)p[i][j]=r.Next(1,maxP+1);}
        return new(){Name=name,Jobs=jobs,Machines=machines,P=p};
    }
}

/// <summary>Independent exact checks (separate from the search code): permutation validity and makespan recursion
/// C(i,k)=max(C(i-1,k),C(i,k-1))+p(i,π_k) in Int64.</summary>
public static class FlowShopVerifier
{
    public sealed record Verdict(bool Valid,long Makespan,string Detail);
    public static Verdict Check(FlowShop f,int[] perm,long? claimed=null)
    {
        if(perm.Length!=f.Jobs)return new(false,0,"length");
        var seen=new bool[f.Jobs];
        foreach(var j in perm){if(j<0||j>=f.Jobs||seen[j])return new(false,0,"not a permutation");seen[j]=true;}
        var c=new long[f.Machines];
        foreach(var j in perm){c[0]+=f.P[0][j];for(int i=1;i<f.Machines;i++)c[i]=Math.Max(c[i],c[i-1])+f.P[i][j];}
        var mk=c[^1];
        if(claimed is {} cl&&cl!=mk)return new(false,mk,$"claimed {cl} but makespan is {mk}");
        return new(true,mk,"ok");
    }

    /// <summary>Taillard's lower bound, valid for every permutation: for machine i, every schedule must wait the
    /// smallest head (work on machines before i) of the first job, process all of machine i, then the smallest tail
    /// of the last job; and every job needs its total processing time. Heads/tails use distinct-job refinement only
    /// when n &gt; 1 (first and last job differ).</summary>
    /// <summary>Strongest valid bound available: max of Taillard's bound and the two-machine bound.</summary>
    public static long LowerBound(FlowShop f)=>Math.Max(TaillardBound(f),TwoMachineBound(f));

    public static long TaillardBound(FlowShop f)
    {
        long best=0;
        for(int j=0;j<f.Jobs;j++){long s=0;for(int i=0;i<f.Machines;i++)s+=f.P[i][j];best=Math.Max(best,s);}
        var head=new long[f.Machines,f.Jobs];var tail=new long[f.Machines,f.Jobs];
        for(int j=0;j<f.Jobs;j++)
        {
            long h=0;for(int i=0;i<f.Machines;i++){head[i,j]=h;h+=f.P[i][j];}
            long t=0;for(int i=f.Machines-1;i>=0;i--){tail[i,j]=t;t+=f.P[i][j];}
        }
        for(int i=0;i<f.Machines;i++)
        {
            long load=0;for(int j=0;j<f.Jobs;j++)load+=f.P[i][j];
            long lb;
            if(f.Jobs==1)lb=head[i,0]+load+tail[i,0];
            else
            {   // min over ordered pairs (first a, last b, a != b) of head[a]+tail[b]
                int a1=-1,a2=-1,b1=-1,b2=-1;
                for(int j=0;j<f.Jobs;j++)
                {
                    if(a1<0||head[i,j]<head[i,a1]){a2=a1;a1=j;}else if(a2<0||head[i,j]<head[i,a2])a2=j;
                    if(b1<0||tail[i,j]<tail[i,b1]){b2=b1;b1=j;}else if(b2<0||tail[i,j]<tail[i,b2])b2=j;
                }
                var ht=a1!=b1?head[i,a1]+tail[i,b1]:Math.Min(head[i,a1]+tail[i,b2],head[i,a2]+tail[i,b1]);
                lb=ht+load;
            }
            best=Math.Max(best,lb);
        }
        return best;
    }

    /// <summary>Two-machine relaxation bound (Lageweg, Lenstra &amp; Rinnooy Kan 1978): for machines u &lt; v, give every
    /// other machine infinite capacity. What remains is a permutation two-machine flow shop with processing a_j=p(u,j),
    /// b_j=p(v,j) and time lag l_j = work of job j strictly between u and v, solved exactly by Johnson's rule on
    /// (a_j+l_j, b_j+l_j) (Mitten 1959). Add the smallest head before u and the smallest tail after v.</summary>
    public static long TwoMachineBound(FlowShop f)
    {
        int n=f.Jobs,m=f.Machines;long best=0;
        for(int u=0;u<m;u++)for(int v=u+1;v<m;v++)
        {
            var lag=new long[n];long minHead=long.MaxValue,minTail=long.MaxValue;
            for(int j=0;j<n;j++)
            {
                long l=0;for(int k=u+1;k<v;k++)l+=f.P[k][j];lag[j]=l;
                long h=0;for(int k=0;k<u;k++)h+=f.P[k][j];minHead=Math.Min(minHead,h);
                long t=0;for(int k=v+1;k<m;k++)t+=f.P[k][j];minTail=Math.Min(minTail,t);
            }
            // Johnson: jobs with a'<=b' first by increasing a', then the rest by decreasing b'
            var order=Enumerable.Range(0,n).Select(j=>(j,A:f.P[u][j]+lag[j],B:f.P[v][j]+lag[j])).ToArray();
            var first=order.Where(x=>x.A<=x.B).OrderBy(x=>x.A).ThenBy(x=>x.j);
            var second=order.Where(x=>x.A>x.B).OrderByDescending(x=>x.B).ThenBy(x=>x.j);
            long c1=0,c2=0;
            foreach(var x in first.Concat(second)){c1+=f.P[u][x.j];c2=Math.Max(c2,c1+lag[x.j])+f.P[v][x.j];}
            best=Math.Max(best,minHead+c2+minTail);
        }
        return best;
    }
}

/// <summary>NEH (Nawaz-Enscore-Ham 1983) with Taillard's O(nm) insertion evaluation, plus Iterated Greedy
/// (Ruiz &amp; Stützle 2007: destruction d, greedy reconstruction, insertion local search, constant-temperature
/// acceptance). Deterministic for a given seed; anytime via onImproved.</summary>
public static class FlowShopSearch
{
    public static long Makespan(FlowShop f,ReadOnlySpan<int> perm)
    {
        Span<long> c=stackalloc long[f.Machines];c.Clear();
        foreach(var j in perm){c[0]+=f.P[0][j];for(int i=1;i<f.Machines;i++)c[i]=Math.Max(c[i],c[i-1])+f.P[i][j];}
        return c[^1];
    }

    /// <summary>Best position to insert job into seq (Taillard acceleration). Returns (position, makespan).</summary>
    public static (int Pos,long Cmax) BestInsertion(FlowShop f,List<int> seq,int job,long[,] e,long[,] q,long[,] fwd)
    {
        int n=seq.Count,m=f.Machines;
        // e: earliest completion heads of prefix, q: tails of suffix
        for(int k=0;k<n;k++)for(int i=0;i<m;i++){var p=f.P[i][seq[k]];e[k,i]=Math.Max(k>0?e[k-1,i]:0,i>0?e[k,i-1]:0)+p;}
        for(int k=n-1;k>=0;k--)for(int i=m-1;i>=0;i--){var p=f.P[i][seq[k]];q[k,i]=Math.Max(k<n-1?q[k+1,i]:0,i<m-1?q[k,i+1]:0)+p;}
        long best=long.MaxValue;int bp=0;
        for(int pos=0;pos<=n;pos++)
        {
            long cmax=0;
            for(int i=0;i<m;i++)
            {
                fwd[pos,i]=Math.Max(pos>0?e[pos-1,i]:0,i>0?fwd[pos,i-1]:0)+f.P[i][job];
                cmax=Math.Max(cmax,fwd[pos,i]+(pos<n?q[pos,i]:0));
            }
            if(cmax<best){best=cmax;bp=pos;}
        }
        return (bp,best);
    }

    public sealed class Work(FlowShop f)
    {
        public readonly long[,] E=new long[f.Jobs+1,f.Machines],Q=new long[f.Jobs+1,f.Machines],F=new long[f.Jobs+2,f.Machines];
    }

    public static int[] Neh(FlowShop f)
    {
        var w=new Work(f);
        var order=Enumerable.Range(0,f.Jobs).OrderByDescending(j=>{long s=0;for(int i=0;i<f.Machines;i++)s+=f.P[i][j];return s;}).ThenBy(j=>j).ToArray();
        var seq=new List<int>{order[0]};
        for(int k=1;k<order.Length;k++){var (p,_)=BestInsertion(f,seq,order[k],w.E,w.Q,w.F);seq.Insert(p,order[k]);}
        return seq.ToArray();
    }

    public sealed record Result(int[] Permutation,long Makespan,long NehMakespan,int Iterations,double Seconds,double SecondsToBest,List<(double T,long C)> Trace);

    public static Result IteratedGreedy(FlowShop f,TimeSpan budget,int seed,int d=4,double tempFactor=0.4,Action<int[],long>? onImproved=null,CancellationToken ct=default,int maxIterations=int.MaxValue)
    {
        var sw=System.Diagnostics.Stopwatch.StartNew();var rnd=new Random(seed);var w=new Work(f);
        long total=0;for(int i=0;i<f.Machines;i++)for(int j=0;j<f.Jobs;j++)total+=f.P[i][j];
        double temp=tempFactor*total/(f.Jobs*f.Machines*10.0);
        var cur=new List<int>(Neh(f));long curC=Makespan(f,System.Runtime.InteropServices.CollectionsMarshal.AsSpan(cur));long neh=curC;
        cur=LocalSearch(f,cur,ref curC,rnd,w);
        var best=cur.ToArray();long bestC=curC;double tBest=sw.Elapsed.TotalSeconds;var trace=new List<(double,long)>{(tBest,bestC)};
        onImproved?.Invoke(best,bestC);int it=0;
        while(sw.Elapsed<budget&&!ct.IsCancellationRequested&&it<maxIterations)
        {
            it++;var s=new List<int>(cur);var removed=new List<int>();
            for(int r=0;r<Math.Min(d,s.Count-1);r++){int k=rnd.Next(s.Count);removed.Add(s[k]);s.RemoveAt(k);}
            foreach(var j in removed){var (p,_)=BestInsertion(f,s,j,w.E,w.Q,w.F);s.Insert(p,j);}
            long sc=Makespan(f,System.Runtime.InteropServices.CollectionsMarshal.AsSpan(s));
            s=LocalSearch(f,s,ref sc,rnd,w);
            if(sc<curC){cur=s;curC=sc;if(sc<bestC){bestC=sc;best=s.ToArray();tBest=sw.Elapsed.TotalSeconds;trace.Add((tBest,bestC));onImproved?.Invoke(best,bestC);}}
            else if(rnd.NextDouble()<=Math.Exp(-(sc-curC)/temp)){cur=s;curC=sc;}
        }
        return new(best,bestC,neh,it,sw.Elapsed.TotalSeconds,tBest,trace);
    }

    private static List<int> LocalSearch(FlowShop f,List<int> s,ref long c,Random rnd,Work w)
    {
        bool improved=true;
        while(improved)
        {
            improved=false;
            foreach(var j in s.OrderBy(_=>rnd.Next()).ToArray())
            {
                int at=s.IndexOf(j);s.RemoveAt(at);
                var (p,cm)=BestInsertion(f,s,j,w.E,w.Q,w.F);
                if(cm<c){s.Insert(p,j);c=cm;improved=true;}else s.Insert(at,j);
            }
        }
        return s;
    }
}
