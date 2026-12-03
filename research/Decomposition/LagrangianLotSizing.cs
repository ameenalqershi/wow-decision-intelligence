using System.Diagnostics;
using System.Numerics;
using WowDi.Research.Sparse;

namespace WowDi.Research.Decomposition;

/// <summary>Lagrangian relaxation of the capacity rows of CLST, decomposing by product into uncapacitated lot-sizing
/// subproblems solved exactly by Wagner–Whitin dynamic programming (shortest path on a DAG; Thizy &amp; Van Wassenhove 1985,
/// Trigeiro-Thomas-McClain 1989). For multipliers λ ≥ 0:
///   L(λ) = Σ_p WW_p(λ) − Σ_{k,t} λ_kt C_kt  ≤  OPT   (weak duality, valid for ANY λ ≥ 0).
/// Certification: λ is rounded to a common denominator Q (any λ ≥ 0 is valid), all subproblem costs become integers,
/// the DP runs in exact Int64, and every subproblem returns shortest-path potentials π with π_0 = 0,
/// π_j ≤ π_i + arc(i,j) for all arcs and π_T = cost of a returned path — an O(T²) certificate an independent checker
/// re-verifies. Subproblem optimality over all integer plans relies on the zero-inventory-ordering theorem (Wagner &amp;
/// Whitin 1958), applicable because costs are nonnegative, there is no initial inventory and the bound M exceeds total
/// demand (checked). Upper bound: λ-guided plans repaired for capacity (push the excess of a lot to the next period),
/// then verified exactly on the original sparse model by the independent SparseVerifier.</summary>
public static class LagrangianLotSizing
{
    public sealed record Result(BigInteger CertifiedBoundNumerator,long Denominator,string CertifiedBound,long UpperBound,
        long LotForLotCost,double Gap,int Iterations,double Seconds,double CertifySeconds,bool CertificateValid,
        bool[,] BestPlan,List<(int Iter,double Bound,long Ub)> Trace)
    {
        /// <summary>The certificate: multipliers lambda[k,t] as numerators over Denominator (all >= 0).</summary>
        public long[,]? Lambda{get;init;}
    }

    /// <summary>Phase 9: the Lagrangian bound for GIVEN multipliers (numerators over den), recomputed from scratch: every
    /// product subproblem solved exactly and its optimality checked with shortest-path potentials. Weak duality makes the
    /// result a valid lower bound for any lambda >= 0. Null when the multipliers are malformed or a check fails.</summary>
    public static BigInteger? BoundFromMultipliers(LotSizingData m,long[,] lam,long den,int parallelism=1)
    {
        int P=m.P,T=m.T,R=m.R;
        if(den<=0||lam.GetLength(0)!=R||lam.GetLength(1)!=T)return null;
        for(int k=0;k<R;k++)for(int t=0;t<T;t++)if(lam[k,t]<0)return null;
        BigInteger total=0;bool valid=true;object gate=new();
        try
        {
            Parallel.For(0,P,new ParallelOptions{MaxDegreeOfParallelism=Math.Max(1,parallelism)},()=>(BigInteger.Zero,true),(p,_,acc)=>
            {
                var unit=new long[T];var setup=new long[T];
                for(int t=0;t<T;t++)
                {
                    long u=m.Unit[p,t]*den,s=m.Setup[p,t]*den;
                    for(int k=0;k<R;k++){u=checked(u+lam[k,t]*m.A[p,k]);s=checked(s+lam[k,t]*m.B[p,k]);}
                    unit[t]=u;setup[t]=s;
                }
                var (cost,pi,_)=SolveScaled(m,p,unit,setup,den);
                return (acc.Item1+cost,acc.Item2&&CheckCertificateScaled(m,p,unit,setup,pi,cost,den));
            },acc=>{lock(gate){total+=acc.Item1;valid&=acc.Item2;}});
        }
        catch(AggregateException ex) when(ex.InnerExceptions.All(e=>e is OverflowException)){return null;}
        if(!valid)return null;
        BigInteger capTerm=0;for(int k=0;k<R;k++)for(int t=0;t<T;t++)capTerm+=(BigInteger)lam[k,t]*m.Cap[k,t];
        return total-capTerm;
    }

    public static Result Run(LotSizingData m,int iterations,int parallelism,long denominator=1L<<16)
    {
        if(cumMax(m)>=LotSizingData.M)throw new InvalidOperationException("WW applicability: total demand must stay below M.");
        var sw=Stopwatch.StartNew();
        int P=m.P,T=m.T,R=m.R;
        var lambda=new double[R,T];
        long ub=LotForLot(m,out var lflPlan);long lfl=ub;var bestPlan=lflPlan;
        double bestBound=double.NegativeInfinity;var bestLambda=new double[R,T];
        double theta=2.0;int sinceImprove=0;var trace=new List<(int,double,long)>();
        int iter=0;bool[][]? lastPlans=null;
        // repair cost grows with P; run it on a schedule (every iteration for small models) and once more at the end
        int repairEvery=Math.Max(1,(int)Math.Min(20,P/2000));
        for(;iter<iterations;iter++)
        {
            var (bound,usage,plans)=Evaluate(m,lambda,parallelism);
            if(bound>bestBound+1e-9){bestBound=bound;Array.Copy(lambda,bestLambda,lambda.Length);sinceImprove=0;}else if(++sinceImprove>=8){theta/=2;sinceImprove=0;}
            if(iter%repairEvery==0||iter==iterations-1)
            {var (repUb,repPlan)=Repair(m,plans);if(repUb<ub){ub=repUb;bestPlan=repPlan;}}
            lastPlans=plans;
            trace.Add((iter,bound,ub));
            double norm=0;var g=new double[R,T];
            for(int k=0;k<R;k++)for(int t=0;t<T;t++){g[k,t]=usage[k,t]-m.Cap[k,t];if(g[k,t]>0||lambda[k,t]>0)norm+=g[k,t]*g[k,t];}
            if(norm==0||(ub-bestBound)/Math.Max(1,ub)<1e-6||theta<1e-6)break;
            double step=theta*(ub-bound)/norm;
            for(int k=0;k<R;k++)for(int t=0;t<T;t++)lambda[k,t]=Math.Max(0,lambda[k,t]+step*g[k,t]);
        }
        if(lastPlans is not null){var (fu,fp)=Repair(m,lastPlans);if(fu<ub){ub=fu;bestPlan=fp;}}
        var solve=sw.Elapsed.TotalSeconds;
        // Exact certification at the best multipliers, rounded to multiples of 1/denominator (still λ ≥ 0, still valid).
        var cw=Stopwatch.StartNew();
        var lam=new long[R,T];for(int k=0;k<R;k++)for(int t=0;t<T;t++)lam[k,t]=(long)Math.Floor(bestLambda[k,t]*denominator);
        BigInteger total=0;bool valid=true;object gate=new();
        Parallel.For(0,P,new ParallelOptions{MaxDegreeOfParallelism=Math.Max(1,parallelism)},()=>(BigInteger.Zero,true),(p,_,acc)=>
        {
            var unit=new long[T];var setup=new long[T];
            for(int t=0;t<T;t++)
            {
                long u=m.Unit[p,t]*denominator,s=m.Setup[p,t]*denominator;
                for(int k=0;k<R;k++){u=checked(u+lam[k,t]*m.A[p,k]);s=checked(s+lam[k,t]*m.B[p,k]);}
                unit[t]=u;setup[t]=s;
            }
            var (cost,pi,_)=SolveScaled(m,p,unit,setup,denominator);
            bool ok=CheckCertificateScaled(m,p,unit,setup,pi,cost,denominator);
            return (acc.Item1+cost,acc.Item2&&ok);
        },acc=>{lock(gate){total+=acc.Item1;valid&=acc.Item2;}});
        BigInteger capTerm=0;for(int k=0;k<R;k++)for(int t=0;t<T;t++)capTerm+=(BigInteger)lam[k,t]*m.Cap[k,t];
        var num=total-capTerm;                          // bound = num / denominator
        var certifySecs=cw.Elapsed.TotalSeconds;
        var q=Q.Of(num,denominator);
        // integral objective: round the bound up
        var lb=q.Ceiling();
        double gap=ub==0?0:(double)(ub-lb)/ub;
        return new(num,denominator,lb.ToString(),ub,lfl,gap,iter,solve,certifySecs,valid,bestPlan,trace){Lambda=lam};
    }

    private static long cumMax(LotSizingData m){long mx=0;for(int p=0;p<m.P;p++){long s=0;for(int t=0;t<m.T;t++)s+=m.D[p,t];mx=Math.Max(mx,s);}return mx;}

    // Scaled variants: holding costs multiplied by the denominator so every arc cost is an exact integer.
    private static (long Cost,long[] Pi,bool[] Lots) SolveScaled(LotSizingData m,int p,long[] unit,long[] setup,long den)
    {
        int T=m.T;var pi=new long[T+1];var pred=new int[T+1];var cum=new long[T+1];for(int t=0;t<T;t++)cum[t+1]=cum[t]+m.D[p,t];
        for(int j=1;j<=T;j++){long best=long.MaxValue;int arg=-1;for(int i=0;i<j;i++){long v=checked(pi[i]+ArcScaled(m,p,i,j,unit,setup,cum,den));if(v<best){best=v;arg=i;}}pi[j]=best;pred[j]=arg;}
        var lots=new bool[T];for(int j=T;j>0;j=pred[j]){int i=pred[j];lots[i]=cum[j]-cum[i]>0;}
        return (pi[T],pi,lots);
    }
    private static long ArcScaled(LotSizingData m,int p,int i,int j,long[] unit,long[] setup,long[] cum,long den)
    {
        long q=cum[j]-cum[i];if(q==0)return 0;
        long c=checked(setup[i]+unit[i]*q);
        for(int t=i;t<j-1;t++)c=checked(c+m.Hold[p,t]*den*(cum[j]-cum[t+1]));
        return c;
    }
    /// <summary>Independent check (separate loop, no reuse of the DP predecessor logic).</summary>
    public static bool CheckCertificateScaled(LotSizingData m,int p,long[] unit,long[] setup,long[] pi,long claimed,long den)
    {
        int T=m.T;var cum=new long[T+1];for(int t=0;t<T;t++)cum[t+1]=cum[t]+m.D[p,t];
        if(pi.Length!=T+1||pi[0]!=0||pi[T]!=claimed)return false;
        for(int j=1;j<=T;j++)
        {
            bool tight=false;
            for(int i=0;i<j;i++){long c=ArcScaled(m,p,i,j,unit,setup,cum,den);if(pi[j]>pi[i]+c)return false;if(pi[j]==pi[i]+c)tight=true;}
            if(!tight)return false;
        }
        return true;
    }

    private static (double Bound,double[,] Usage,bool[][] Plans) Evaluate(LotSizingData m,double[,] lambda,int parallelism)
    {
        int P=m.P,T=m.T,R=m.R;
        var plans=new bool[P][];var usageParts=new List<double[,]>();double total=0;object gate=new();
        Parallel.For(0,P,new ParallelOptions{MaxDegreeOfParallelism=Math.Max(1,parallelism)},()=>(0.0,new double[R,T]),(p,_,acc)=>
        {
            // double-precision DP for the search phase only (certification is exact, separately)
            var cum=new long[T+1];for(int t=0;t<T;t++)cum[t+1]=cum[t]+m.D[p,t];
            var unit=new double[T];var setup=new double[T];
            for(int t=0;t<T;t++){double u=m.Unit[p,t],s=m.Setup[p,t];for(int k=0;k<R;k++){u+=lambda[k,t]*m.A[p,k];s+=lambda[k,t]*m.B[p,k];}unit[t]=u;setup[t]=s;}
            var f=new double[T+1];var pred=new int[T+1];
            for(int j=1;j<=T;j++)
            {
                double best=double.MaxValue;int arg=0;
                for(int i=0;i<j;i++)
                {
                    long q=cum[j]-cum[i];double c=0;
                    if(q>0){c=setup[i]+unit[i]*q;for(int t=i;t<j-1;t++)c+=m.Hold[p,t]*(cum[j]-cum[t+1]);}
                    if(f[i]+c<best){best=f[i]+c;arg=i;}
                }
                f[j]=best;pred[j]=arg;
            }
            var lots=new bool[T];for(int j=T;j>0;j=pred[j]){int i=pred[j];lots[i]=cum[j]-cum[i]>0;}
            plans[p]=lots;
            int tt=0;while(tt<T){int j=tt+1;while(j<T&&!lots[j])j++;long q=cum[j]-cum[tt];if(lots[tt]&&q>0)for(int k=0;k<R;k++)acc.Item2[k,tt]+=m.A[p,k]*q+m.B[p,k];tt=j;}
            return (acc.Item1+f[T],acc.Item2);
        },acc=>{lock(gate){total+=acc.Item1;usageParts.Add(acc.Item2);}});
        var usage=new double[R,T];foreach(var u in usageParts)for(int k=0;k<R;k++)for(int t=0;t<T;t++)usage[k,t]+=u[k,t];
        double cap=0;for(int k=0;k<R;k++)for(int t=0;t<T;t++)cap+=lambda[k,t]*m.Cap[k,t];
        return (total-cap,usage,plans);
    }

    /// <summary>Lot-for-lot plan (the traditional baseline; feasible by construction) and its exact cost.</summary>
    public static long LotForLot(LotSizingData m,out bool[,] plan)
    {
        plan=new bool[m.P,m.T];for(int p=0;p<m.P;p++)for(int t=0;t<m.T;t++)plan[p,t]=true;
        return Cost(m,plan);
    }

    public static long Cost(LotSizingData m,bool[,] plan)
    {
        var v=m.Assignment(plan);long c=0;
        for(int p=0;p<m.P;p++)for(int t=0;t<m.T;t++){int x=m.X(p,t);c+=m.Unit[p,t]*v[x]+m.Hold[p,t]*v[x+1]+m.Setup[p,t]*v[x+2];}
        return c;
    }

    /// <summary>Capacity repair, period by period: while a period is overloaded, split the largest lot there by moving the
    /// demand of its last covered period into a new lot one period later (keeps zero-inventory ordering, shifts load
    /// forward). Lot-for-lot is feasible, so the procedure terminates with a feasible plan. Then greedy lot merging where
    /// capacity allows and cost decreases.</summary>
    public static (long Cost,bool[,] Plan) Repair(LotSizingData m,bool[][] plans)
    {
        int P=m.P,T=m.T,R=m.R;var plan=new bool[P,T];
        for(int p=0;p<P;p++)for(int t=0;t<T;t++)plan[p,t]=plans[p][t]||(t==0);
        var load=new long[R,T];
        long LotQty(int p,int t){int j=t+1;while(j<T&&!plan[p,j])j++;long q=0;for(int u=t;u<j;u++)q+=m.D[p,u];return q;}
        void AddLoad(int p,int t,int sign){long q=LotQty(p,t);if(q>0)for(int k=0;k<R;k++)load[k,t]+=sign*(m.A[p,k]*q+m.B[p,k]);}
        for(int p=0;p<P;p++)for(int t=0;t<T;t++)if(plan[p,t])AddLoad(p,t,1);
        bool Over(int t){for(int k=0;k<R;k++)if(load[k,t]>m.Cap[k,t])return true;return false;}
        for(int t=0;t<T;t++)
        {
            while(Over(t))
            {
                int bestP=-1;long bestQ=0;
                for(int p=0;p<P;p++)if(plan[p,t]){long q=LotQty(p,t);if(q>m.D[p,t]&&q>bestQ){bestQ=q;bestP=p;}}
                if(bestP<0)throw new InvalidOperationException("repair failed: no splittable lot (capacity below lot-for-lot)");
                // split: the lot at t now covers [t, last-1]; a new lot starts at the last covered period.
                int j=t+1;while(j<T&&!plan[bestP,j])j++;
                int last=j-1;while(last>t&&m.D[bestP,last]==0)last--;
                AddLoad(bestP,t,-1);plan[bestP,last]=true;AddLoad(bestP,t,1);AddLoad(bestP,last,1);
            }
        }
        // merging pass: remove a lot start if the merged lot fits capacity and lowers cost
        for(int p=0;p<P;p++)for(int t=1;t<T;t++)
        {
            if(!plan[p,t])continue;
            int prev=t-1;while(prev>0&&!plan[p,prev])prev--;
            long before=SegCost(m,p,plan);
            AddLoad(p,prev,-1);AddLoad(p,t,-1);plan[p,t]=false;AddLoad(p,prev,1);
            bool fits=!Over(prev);long after=SegCost(m,p,plan);
            if(!fits||after>=before){AddLoad(p,prev,-1);plan[p,t]=true;AddLoad(p,prev,1);AddLoad(p,t,1);}
        }
        return (Cost(m,plan),plan);
    }
    private static long SegCost(LotSizingData m,int p,bool[,] plan)
    {
        long c=0;int t=0;
        while(t<m.T){int j=t+1;while(j<m.T&&!plan[p,j])j++;long q=0;for(int u=t;u<j;u++)q+=m.D[p,u];
            if(q>0){c+=m.Setup[p,t]+m.Unit[p,t]*q;long inv=q;for(int u=t;u<j;u++){inv-=m.D[p,u];c+=m.Hold[p,u]*inv;}}t=j;}
        return c;
    }
}
