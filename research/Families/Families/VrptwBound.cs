using Google.OrTools.LinearSolver;
using LpSolver = Google.OrTools.LinearSolver.Solver;

namespace WowDi.Research.Families;

/// <summary>Certified lower bound for VRPTW (total distance, x10 integral) by column generation over ng-routes
/// (Baldacci, Mingozzi &amp; Roberti 2011) with the Lagrangian/Lasdon bound
///   LB(π) = Σ_i π_i + K · min(0, min_{r ∈ ng-routes} (c_r − Σ_{i∈r} a_ir π_i))
/// valid for ANY π because every feasible solution uses at most K elementary routes (a subset of ng-routes) covering each
/// customer exactly once. π is fixed to rationals with denominator <see cref="Scale"/>; reduced costs are then integers
/// in units of 1/Scale, so the pricing minimum and the bound are exact. Since every route cost is integral, ⌈LB⌉ is valid.
/// The master LP (GLOP) only proposes π; it is never trusted.</summary>
public static class VrptwBound
{
    public const long Scale=1000;
    public sealed record Certificate(long[] PiScaled,int K,long MinReducedCostScaled,long BoundCeil,bool Exact,int NgSize);
    public sealed record Result(Certificate? Cert,double LpValue,int Columns,int Iterations,double Seconds,string Stop,List<(double T,long Lb)> Trace);

    // ------------------------------------------------------------------ ng-route labelling (pricing)
    public sealed class Pricer
    {
        private readonly Vrptw _p;private readonly UInt128[] _ng;private readonly int[][] _succ;
        public Pricer(Vrptw p,int ngSize,int arcNeighbours)
        {
            _p=p;int n=p.Nodes;var D=p.D;_ng=new UInt128[n];
            for(int i=1;i<n;i++)foreach(var j in Enumerable.Range(1,n-1).OrderBy(j=>D[i,j]).ThenBy(j=>j).Take(ngSize))_ng[i]|=UInt128.One<<j;
            _ng[0]=0;
            _succ=new int[n][];
            for(int i=0;i<n;i++)
            {
                var cand=Enumerable.Range(1,n-1).Where(j=>j!=i&&Feasible(i,j));
                _succ[i]=(i==0||arcNeighbours>=n?cand:cand.OrderBy(j=>D[i,j]).ThenBy(j=>j).Take(arcNeighbours)).ToArray();
            }
        }
        private bool Feasible(int i,int j)=>Math.Max(_p.Ready[i]+(i==0?0:_p.Service[i])+_p.D[i,j],_p.Ready[j])<=_p.Due[j]&&_p.Demand[i]+_p.Demand[j]<=_p.Capacity;

        private sealed class Label{public int Node;public long Rc,Time,Load;public UInt128 Ng;public Label? Parent;public bool Dead;}

        /// <summary>Minimum reduced cost (scaled) over all ng-routes reachable within the arc set, plus up to maxCols negative
        /// routes. Returns exact=false if the label budget or deadline was hit (then the minimum is NOT certified).</summary>
        public (long MinRc,List<int[]> Routes,bool Exact) Price(long[] piScaled,int maxCols,long labelBudget,DateTime deadline,long entryThreshold=0)
        {
            var p=_p;var D=p.D;int n=p.Nodes;var buckets=new List<Label>[n];for(int i=0;i<n;i++)buckets[i]=[];
            var queue=new PriorityQueue<Label,long>();
            var start=new Label{Node=0,Rc=0,Time=p.Ready[0],Load=0,Ng=0};queue.Enqueue(start,start.Time);
            long best=long.MaxValue;var found=new List<(long Rc,Label L)>();long made=0;bool exact=true;
            while(queue.TryDequeue(out var L,out _))
            {
                if(L.Dead)continue;
                if(++made>labelBudget||(made&1023)==0&&DateTime.UtcNow>deadline){exact=false;break;}
                foreach(var j in _succ[L.Node])
                {
                    if(((L.Ng>>j)&UInt128.One)!=UInt128.Zero)continue;
                    long load=L.Load+p.Demand[j];if(load>p.Capacity)continue;
                    long t=Math.Max(L.Time+(L.Node==0?0:p.Service[L.Node])+D[L.Node,j],p.Ready[j]);if(t>p.Due[j])continue;
                    if(t+p.Service[j]+D[j,0]>p.Due[0])continue;
                    long rc=L.Rc+D[L.Node,j]*Scale-piScaled[j];
                    var nl=new Label{Node=j,Rc=rc,Time=t,Load=load,Ng=(L.Ng&_ng[j])|(UInt128.One<<j),Parent=L};
                    if(Dominated(buckets[j],nl))continue;
                    buckets[j].Add(nl);queue.Enqueue(nl,t);
                    long close=rc+D[j,0]*Scale;
                    if(close<best)best=close;
                    if(close<entryThreshold)found.Add((close,nl));   // column-generation entry: c - Σπ < μ (fleet dual)
                }
            }
            var routes=found.OrderBy(f=>f.Rc).Take(maxCols).Select(f=>Path(f.L)).ToList();
            return (best==long.MaxValue?0:Math.Min(best,long.MaxValue),routes,exact);
        }

        private static bool Dominated(List<Label> bucket,Label nl)
        {
            for(int k=bucket.Count-1;k>=0;k--)
            {
                var o=bucket[k];
                if(o.Dead)continue;
                if(o.Rc<=nl.Rc&&o.Time<=nl.Time&&o.Load<=nl.Load&&(o.Ng&~nl.Ng)==UInt128.Zero)return true;
                if(nl.Rc<=o.Rc&&nl.Time<=o.Time&&nl.Load<=o.Load&&(nl.Ng&~o.Ng)==UInt128.Zero){o.Dead=true;bucket.RemoveAt(k);}
            }
            return false;
        }
        private static int[] Path(Label l){var r=new List<int>();for(var c=l;c is not null&&c.Node!=0;c=c.Parent)r.Add(c.Node);r.Reverse();return r.ToArray();}
    }

    // ------------------------------------------------------------------ column generation
    public static Result Solve(Vrptw p,IEnumerable<IReadOnlyList<int>> seedRoutes,TimeSpan budget,int ngSize=8)
    {
        var sw=System.Diagnostics.Stopwatch.StartNew();var deadline=DateTime.UtcNow+budget;int n=p.Nodes,K=p.Vehicles;var D=p.D;
        var cols=new List<int[]>();var seen=new HashSet<string>();
        void AddCol(IReadOnlyList<int> r){var key=string.Join(',',r);if(r.Count>0&&seen.Add(key))cols.Add(r.ToArray());}
        for(int i=1;i<n;i++)AddCol([i]);foreach(var r in seedRoutes)AddCol(r);
        var heur=new Pricer(p,ngSize,20);var exactPricer=new Pricer(p,ngSize,n);
        var trace=new List<(double,long)>();Certificate? bestCert=null;double lp=double.NaN;int it=0;string stop="budget";
        while(DateTime.UtcNow<deadline)
        {
            it++;
            (double Value,double[] Pi,double Mu) mres;
            try{mres=Master(p,cols,false);}
            catch(InvalidOperationException){try{mres=Master(p,cols,true);}catch(InvalidOperationException ex){stop="master LP failed ("+ex.Message+"); best certified bound kept";break;}}
            var (val,pi,mu)=mres;lp=val;
            var piScaled=pi.Select(v=>(long)Math.Floor(v*Scale)).ToArray();piScaled[0]=0;long muScaled=(long)Math.Floor(Math.Min(0,mu)*Scale);
            var h=heur.Price(piScaled,60,400_000,deadline,muScaled);
            int before=cols.Count;foreach(var r in h.Routes)AddCol(r);
            if(cols.Count>before)continue;
            // heuristic pricing found nothing: run exact pricing -> certified Lasdon bound
            var e=exactPricer.Price(piScaled,60,50_000_000,deadline,muScaled);
            if(!e.Exact){stop="exact pricing hit the deadline";break;}
            var cert=MakeCert(piScaled,K,e.MinRc,ngSize);
            if(bestCert is null||cert.BoundCeil>bestCert.BoundCeil)bestCert=cert;
            trace.Add((sw.Elapsed.TotalSeconds,cert.BoundCeil));
            int before2=cols.Count;foreach(var r in e.Routes)AddCol(r);
            if(cols.Count==before2){stop="converged (no improving ng-route)";break;}
        }
        return new(bestCert,lp,cols.Count,it,sw.Elapsed.TotalSeconds,stop,trace);
    }

    public static Certificate MakeCert(long[] piScaled,int K,long minRc,int ng)
    {
        long sum=piScaled.Skip(1).Sum();long lbScaled=sum+K*Math.Min(0,minRc);
        long ceil=lbScaled>=0?(lbScaled+Scale-1)/Scale:-((-lbScaled)/Scale);
        return new(piScaled,K,minRc,ceil,true,ng);
    }

    private static (double Value,double[] Pi,double Mu) Master(Vrptw p,List<int[]> cols,bool alternative)
    {
        using var s=LpSolver.CreateSolver("GLOP")!;
        if(alternative)s.SetSolverSpecificParametersAsString("use_dual_simplex:true use_scaling:false");   // retry after numerical trouble
        var D=p.D;int n=p.Nodes;
        var lam=cols.Select((_,k)=>s.MakeNumVar(0,double.PositiveInfinity,"l"+k)).ToArray();
        var cover=new Constraint[n];for(int i=1;i<n;i++)cover[i]=s.MakeConstraint(1,1);
        // artificial cover variables (cost far above any route) keep the master feasible; the bound stays valid for any π
        long big=0;for(int i=0;i<n;i++)for(int j=0;j<n;j++)big=Math.Max(big,D[i,j]);big=big*2*n+1;
        for(int i=1;i<n;i++){var art=s.MakeNumVar(0,1,"a"+i);cover[i].SetCoefficient(art,1);s.Objective().SetCoefficient(art,big);}
        var fleet=s.MakeConstraint(0,p.Vehicles);
        var obj=s.Objective();
        for(int k=0;k<cols.Count;k++)
        {
            var r=cols[k];long c=0;int prev=0;foreach(var j in r){c+=D[prev,j];prev=j;}c+=D[prev,0];
            obj.SetCoefficient(lam[k],c);fleet.SetCoefficient(lam[k],1);
            foreach(var g in r.GroupBy(j=>j))cover[g.Key].SetCoefficient(lam[k],g.Count());
        }
        obj.SetMinimization();
        var st=s.Solve();if(st!=LpSolver.ResultStatus.OPTIMAL)throw new InvalidOperationException("master LP: "+st);
        var pi=new double[n];for(int i=1;i<n;i++)pi[i]=cover[i].DualValue();
        // fold the fleet dual (<= 0) into nothing: the Lasdon bound uses K explicitly
        return (obj.Value(),pi,fleet.DualValue());
    }
}

/// <summary>Independent checker for a VRPTW bound certificate: recomputes the minimum ng-route reduced cost for the given
/// π by a separate, deliberately simple exact labelling (no heuristic arc filter, no label budget, Dictionary-based
/// dominance) and recomputes the bound. Accepts only if its own minimum is &gt;= the certificate's claimed minimum.</summary>
public static class VrptwBoundChecker
{
    public sealed record Verdict(bool Valid,long RecomputedMinRc,long Bound,string Detail);

    public static Verdict Check(Vrptw p,VrptwBound.Certificate c,TimeSpan limit)
    {
        int n=p.Nodes;var D=p.D;
        if(c.PiScaled.Length!=n||c.PiScaled[0]!=0)return new(false,0,0,"π has wrong shape");
        if(c.K!=p.Vehicles)return new(false,0,0,"K differs from the fleet size");
        var ng=new UInt128[n];
        for(int i=1;i<n;i++){var near=Enumerable.Range(1,n-1).OrderBy(j=>D[i,j]).ThenBy(j=>j).Take(c.NgSize);foreach(var j in near)ng[i]|=UInt128.One<<j;}
        var deadline=DateTime.UtcNow+limit;
        // states: (node, ngset) -> list of non-dominated (time, load, rc); processed in time order
        var front=new SortedDictionary<long,List<(int Node,long Load,long Rc,UInt128 Ng)>>{[p.Ready[0]]=[(0,0,0,UInt128.Zero)]};
        var kept=new Dictionary<(int,UInt128),List<(long T,long L,long Rc)>>();
        long min=long.MaxValue;
        while(front.Count>0)
        {
            if(DateTime.UtcNow>deadline)return new(false,0,0,"checker time limit (not verified)");
            var t0=front.Keys.First();var batch=front[t0];front.Remove(t0);
            foreach(var (node,load,rc,set) in batch)
            for(int j=1;j<n;j++)
            {
                if(j==node||((set>>j)&UInt128.One)!=UInt128.Zero)continue;
                long ld=load+p.Demand[j];if(ld>p.Capacity)continue;
                long t=Math.Max(t0+(node==0?0:p.Service[node])+D[node,j],p.Ready[j]);if(t>p.Due[j]||t+p.Service[j]+D[j,0]>p.Due[0])continue;
                long r=rc+D[node,j]*VrptwBound.Scale-c.PiScaled[j];
                min=Math.Min(min,r+D[j,0]*VrptwBound.Scale);
                var ns=(set&ng[j])|(UInt128.One<<j);
                // dominance only among identical (node, ng-set): simpler and weaker than the producer's, still exact
                var key=(j,ns);if(!kept.TryGetValue(key,out var lst))kept[key]=lst=[];
                if(lst.Any(e=>e.T<=t&&e.L<=ld&&e.Rc<=r))continue;
                lst.RemoveAll(e=>t<=e.T&&ld<=e.L&&r<=e.Rc);lst.Add((t,ld,r));
                if(!front.TryGetValue(t,out var b))front[t]=b=[];b.Add((j,ld,r,ns));
            }
        }
        if(min==long.MaxValue)min=0;
        if(min<c.MinReducedCostScaled)return new(false,min,0,$"claimed minimum reduced cost {c.MinReducedCostScaled} but a route reaches {min}");
        var cert=VrptwBound.MakeCert(c.PiScaled,c.K,c.MinReducedCostScaled,c.NgSize);
        if(cert.BoundCeil!=c.BoundCeil)return new(false,min,0,"bound arithmetic does not match");
        return new(true,min,c.BoundCeil,"ok");
    }
}
