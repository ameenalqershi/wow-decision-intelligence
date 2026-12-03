namespace WowDi.Research.Families;

/// <summary>Adaptive Large Neighbourhood Search for VRPTW (Ropke &amp; Pisinger 2006): random/worst/Shaw removal,
/// greedy/regret-2/regret-3 insertion with O(1) time-window checks (earliest start a, latest start z), adaptive
/// operator weights, simulated annealing on a wall-clock schedule. Objective: total distance (x10 integral);
/// a solution with unserved customers is never reported as a result.</summary>
public static class VrptwAlns
{
    public sealed record Result(List<List<int>>? Routes,long Distance,int Iterations,double Seconds,double SecondsToFirst,double SecondsToBest,List<(double T,long D)> Trace);

    private sealed class Sol
    {
        public List<List<int>> R=[];
        public long Dist;public List<int> Pool=[];          // customers currently not in any route
        public int Unserved=>Pool.Count;
        public Sol Clone()=>new(){R=R.Select(r=>new List<int>(r)).ToList(),Dist=Dist,Pool=new List<int>(Pool)};
        public long Cost=>Dist+Unserved*1_000_000_000L;
    }

    public static Result Solve(Vrptw p,TimeSpan budget,int seed,Action<List<List<int>>,long>? onImproved=null,CancellationToken ct=default,int maxIterations=int.MaxValue)
    {
        var sw=System.Diagnostics.Stopwatch.StartNew();var rnd=new Random(seed);int n=p.Nodes-1;var D=p.D;
        var cur=new Sol();Insert(p,cur,Enumerable.Range(1,n).ToList(),2,rnd,0);
        var best=cur.Clone();double tFirst=best.Unserved==0?sw.Elapsed.TotalSeconds:-1,tBest=sw.Elapsed.TotalSeconds;
        var trace=new List<(double,long)>();if(best.Unserved==0){trace.Add((tBest,best.Dist));onImproved?.Invoke(best.R,best.Dist);}
        double[] wRem={1,1,1},wIns={1,1,1};double[] sRem=new double[3],sIns=new double[3];int[] cRem=new int[3],cIns=new int[3];
        double t0=Math.Max(1,0.05*cur.Dist/Math.Log(2)),tEnd=t0*0.002;int it=0;
        var accepted=new HashSet<long>();
        while(sw.Elapsed<budget&&!ct.IsCancellationRequested&&it<maxIterations)
        {
            it++;double frac=maxIterations<int.MaxValue?(double)it/maxIterations:Math.Min(1,sw.Elapsed.TotalSeconds/budget.TotalSeconds);double temp=t0*Math.Pow(tEnd/t0,frac);   // iteration-capped runs are deterministic
            int ro=Roulette(wRem,rnd),io=Roulette(wIns,rnd);
            var s=cur.Clone();int q=Math.Max(4,Math.Min(n*4/10,(int)(n*(0.1+0.3*rnd.NextDouble()))));
            var removed=ro switch{0=>RemoveRandom(s,q,rnd),1=>RemoveWorst(p,s,q,rnd),_=>RemoveShaw(p,s,q,rnd)};
            Recost(p,s);
            removed.AddRange(s.Pool);s.Pool.Clear();
            Insert(p,s,removed,io==0?1:io+1,rnd,0.1);
            double score=0;
            if(s.Cost<best.Cost)
            {
                best=s.Clone();tBest=sw.Elapsed.TotalSeconds;score=33;
                if(best.Unserved==0){if(tFirst<0)tFirst=tBest;trace.Add((tBest,best.Dist));onImproved?.Invoke(best.R,best.Dist);}
            }
            var key=Hash(s);
            if(s.Cost<cur.Cost){cur=s;score=Math.Max(score,accepted.Add(key)?9:0);}
            else if(rnd.NextDouble()<Math.Exp(-(s.Cost-cur.Cost)/temp)){cur=s;if(accepted.Add(key))score=Math.Max(score,13);}
            sRem[ro]+=score;cRem[ro]++;sIns[io]+=score;cIns[io]++;
            if(it%100==0)
            {
                for(int k=0;k<3;k++){if(cRem[k]>0)wRem[k]=wRem[k]*0.9+0.1*sRem[k]/cRem[k];if(cIns[k]>0)wIns[k]=wIns[k]*0.9+0.1*sIns[k]/cIns[k];wRem[k]=Math.Max(wRem[k],0.05);wIns[k]=Math.Max(wIns[k],0.05);}
                Array.Clear(sRem);Array.Clear(sIns);Array.Clear(cRem);Array.Clear(cIns);
            }
        }
        var covered=best.R.Sum(r=>r.Count)==n&&best.R.SelectMany(r=>r).Distinct().Count()==n;
        return new(best.Unserved==0&&covered?best.R.Where(r=>r.Count>0).ToList():null,best.Dist,it,sw.Elapsed.TotalSeconds,tFirst,tBest,trace);
    }

    private static long Hash(Sol s){long h=17;foreach(var r in s.R.Where(r=>r.Count>0).OrderBy(r=>r[0]))foreach(var c in r)h=h*31+c;return h;}
    private static int Roulette(double[] w,Random r){double t=w.Sum(),x=r.NextDouble()*t;for(int k=0;k<w.Length;k++){x-=w[k];if(x<=0)return k;}return w.Length-1;}

    private static void Recost(Vrptw p,Sol s){s.R.RemoveAll(r=>r.Count==0);long d=0;foreach(var r in s.R)d+=RouteDist(p,r);s.Dist=d;}
    private static long RouteDist(Vrptw p,List<int> r){var D=p.D;long d=0;int prev=0;foreach(var c in r){d+=D[prev,c];prev=c;}return d+D[prev,0];}

    private static List<int> RemoveRandom(Sol s,int q,Random rnd)
    {
        var all=s.R.SelectMany(r=>r).OrderBy(_=>rnd.Next()).Take(q).ToHashSet();
        foreach(var r in s.R)r.RemoveAll(all.Contains);return all.ToList();
    }
    private static List<int> RemoveWorst(Vrptw p,Sol s,int q,Random rnd)
    {
        var D=p.D;var removed=new List<int>();
        while(removed.Count<q)
        {
            var cand=new List<(long Save,int R,int K)>();
            for(int ri=0;ri<s.R.Count;ri++){var r=s.R[ri];for(int k=0;k<r.Count;k++){int a=k>0?r[k-1]:0,b=k<r.Count-1?r[k+1]:0;cand.Add((D[a,r[k]]+D[r[k],b]-D[a,b],ri,k));}}
            if(cand.Count==0)break;cand.Sort((x,y)=>y.Save.CompareTo(x.Save));
            var pick=cand[(int)(Math.Pow(rnd.NextDouble(),3)*cand.Count)];
            removed.Add(s.R[pick.R][pick.K]);s.R[pick.R].RemoveAt(pick.K);
        }
        return removed;
    }
    private static List<int> RemoveShaw(Vrptw p,Sol s,int q,Random rnd)
    {
        var D=p.D;var all=s.R.SelectMany(r=>r).ToList();if(all.Count==0)return [];
        var seed=all[rnd.Next(all.Count)];var removed=new List<int>{seed};
        double dMax=1,tMax=1;foreach(var c in all){dMax=Math.Max(dMax,D[seed,c]);tMax=Math.Max(tMax,Math.Abs(p.Ready[seed]-p.Ready[c]));}
        while(removed.Count<q)
        {
            var r0=removed[rnd.Next(removed.Count)];
            var rest=all.Except(removed).OrderBy(c=>9*D[r0,c]/dMax+3*Math.Abs(p.Ready[r0]-p.Ready[c])/tMax+2*Math.Abs(p.Demand[r0]-p.Demand[c])/(double)p.Capacity).ToList();
            if(rest.Count==0)break;removed.Add(rest[(int)(Math.Pow(rnd.NextDouble(),6)*rest.Count)]);
        }
        var set=removed.ToHashSet();foreach(var r in s.R)r.RemoveAll(set.Contains);return removed;
    }

    /// <summary>Earliest service start a[k] and latest feasible start z[k] for each position of route r.</summary>
    private static void Times(Vrptw p,List<int> r,long[] a,long[] z)
    {
        var D=p.D;int prev=0;long t=p.Ready[0];
        for(int k=0;k<r.Count;k++){int c=r[k];t=Math.Max(t+(prev==0?0:p.Service[prev])+D[prev,c],p.Ready[c]);a[k]=t;prev=c;}
        long lat=p.Due[0];int next=0;
        for(int k=r.Count-1;k>=0;k--){int c=r[k];lat=Math.Min(p.Due[c],lat-D[c,next]-p.Service[c]);z[k]=lat;next=c;}
    }

    /// <summary>Insert customers with k-regret (k=1 greedy). noise: relative random perturbation of insertion costs.</summary>
    private static void Insert(Vrptw p,Sol s,List<int> todo,int k,Random rnd,double noise)
    {
        var D=p.D;todo=new List<int>(todo);var a=new long[p.Nodes+1];var z=new long[p.Nodes+1];
        var load=s.R.Select(r=>r.Sum(c=>(long)p.Demand[c])).ToList();
        double maxD=0;for(int i=0;i<p.Nodes;i++)maxD=Math.Max(maxD,D[0,i]);
        while(todo.Count>0)
        {
            int bestC=-1,bestR=-1,bestPos=-1;double bestKey=double.NegativeInfinity;
            // cache route times
            var ta=new List<long[]>();var tz=new List<long[]>();
            foreach(var r in s.R){var aa=new long[r.Count];var zz=new long[r.Count];Times(p,r,aa,zz);ta.Add(aa);tz.Add(zz);}
            foreach(var c in todo)
            {
                var opts=new List<(double Cost,int R,int Pos)>();
                for(int ri=0;ri<=s.R.Count;ri++)
                {
                    bool fresh=ri==s.R.Count;
                    if(fresh&&s.R.Count>=p.Vehicles)break;
                    var r=fresh?new List<int>():s.R[ri];
                    if((fresh?0:load[ri])+p.Demand[c]>p.Capacity)continue;
                    double bestHere=double.PositiveInfinity;int posHere=-1;
                    for(int pos=0;pos<=r.Count;pos++)
                    {
                        int prev=pos>0?r[pos-1]:0,next=pos<r.Count?r[pos]:0;
                        long arrive=(pos>0?ta[ri][pos-1]+p.Service[prev]:p.Ready[0])+D[prev,c];
                        long st=Math.Max(arrive,p.Ready[c]);if(st>p.Due[c])continue;
                        long nextArrive=st+p.Service[c]+D[c,next];
                        long latestNext=pos<r.Count?tz[ri][pos]:p.Due[0];
                        if(next==0?nextArrive>p.Due[0]:Math.Max(nextArrive,p.Ready[next])>latestNext)continue;
                        double cost=D[prev,c]+D[c,next]-D[prev,next];
                        if(noise>0)cost+=noise*maxD*(2*rnd.NextDouble()-1);
                        if(cost<bestHere){bestHere=cost;posHere=pos;}
                    }
                    if(posHere>=0)opts.Add((bestHere,ri,posHere));
                    if(fresh)break;
                }
                if(opts.Count==0)continue;
                opts.Sort((x,y)=>x.Cost.CompareTo(y.Cost));
                double key;
                if(k<=1)key=-opts[0].Cost;
                else{key=0;for(int h=1;h<k;h++)key+=(h<opts.Count?opts[h].Cost:1e12)-opts[0].Cost;}
                if(key>bestKey||(key==bestKey&&bestC>=0&&opts[0].Cost<0)){bestKey=key;bestC=c;bestR=opts[0].R;bestPos=opts[0].Pos;}
            }
            if(bestC<0)break;
            if(bestR==s.R.Count){s.R.Add([]);load.Add(0);}
            s.R[bestR].Insert(bestPos,bestC);load[bestR]+=p.Demand[bestC];todo.Remove(bestC);
        }
        s.Pool.AddRange(todo);
        Recost(p,s);
    }
}
