using WowDi.Research.Families;
using Xunit;

namespace WowDi.Research.Families.Tests;

public sealed class FlowShopTests
{
    private static IEnumerable<int[]> Permutations(int n)
    {
        var a=Enumerable.Range(0,n).ToArray();
        IEnumerable<int[]> Rec(int k){if(k==n){yield return (int[])a.Clone();yield break;}for(int i=k;i<n;i++){(a[k],a[i])=(a[i],a[k]);foreach(var p in Rec(k+1))yield return p;(a[k],a[i])=(a[i],a[k]);}}
        return Rec(0);
    }

    [Fact]
    public void LowerBoundNeverExceedsBruteForceOptimumAndSearchFindsIt()
    {
        // 600 random instances small enough to enumerate every permutation exactly.
        for(int s=0;s<600;s++)
        {
            var r=new Random(s);int n=r.Next(1,7),m=r.Next(1,6);
            var f=FlowShop.Random($"r{s}",n,m,s,r.Next(1,3)==1?3:99);
            long opt=Permutations(n).Min(p=>FlowShopVerifier.Check(f,p).Makespan);
            Assert.True(FlowShopVerifier.LowerBound(f)<=opt,$"instance {s}: bound above optimum");
            var ig=FlowShopSearch.IteratedGreedy(f,TimeSpan.FromMilliseconds(5),s);
            var v=FlowShopVerifier.Check(f,ig.Permutation,ig.Makespan);
            Assert.True(v.Valid);Assert.True(ig.Makespan>=opt);
            if(n<=4)Assert.Equal(opt,ig.Makespan);   // tiny: the insertion local search reaches the optimum
        }
    }

    [Fact]
    public void BranchAndBoundProvesTheBruteForceOptimumFromAPoorIncumbent()
    {
        for(int s=0;s<300;s++)
        {
            var r=new Random(1000+s);int n=r.Next(1,8),m=r.Next(1,6);var f=FlowShop.Random($"b{s}",n,m,1000+s,r.Next(2)==0?5:99);
            long opt=Permutations(n).Min(p=>FlowShopVerifier.Check(f,p).Makespan);
            var start=Enumerable.Range(0,n).ToArray();var c0=FlowShopVerifier.Check(f,start).Makespan;
            var res=FlowShopBnB.Solve(f,start,c0,TimeSpan.FromSeconds(10));
            Assert.True(res.Proven);Assert.Equal(opt,res.Best);Assert.True(res.RootBound<=opt);
            Assert.Equal(opt,FlowShopVerifier.Check(f,res.Permutation).Makespan);
        }
    }

    [Fact]
    public void AcceleratedInsertionAgreesWithFullEvaluation()
    {
        for(int s=0;s<200;s++)
        {
            var r=new Random(s);int n=r.Next(1,12),m=r.Next(1,8);var f=FlowShop.Random("x",n,m,s);
            var seq=Enumerable.Range(0,n-1).OrderBy(_=>r.Next()).ToList();int job=n-1;var w=new FlowShopSearch.Work(f);
            var (pos,c)=FlowShopSearch.BestInsertion(f,seq,job,w.E,w.Q,w.F);
            long best=long.MaxValue;
            for(int k=0;k<=seq.Count;k++){var t=new List<int>(seq);t.Insert(k,job);best=Math.Min(best,FlowShopVerifier.Check(f,t.ToArray()).Makespan);}
            Assert.Equal(best,c);
            var chosen=new List<int>(seq);chosen.Insert(pos,job);Assert.Equal(best,FlowShopVerifier.Check(f,chosen.ToArray()).Makespan);
        }
    }

    [Fact]
    public void VerifierRejectsTamperedResults()
    {
        var f=FlowShop.Taillard("ta001",20,5,873654221);
        var p=FlowShopSearch.Neh(f);var v=FlowShopVerifier.Check(f,p);Assert.True(v.Valid);
        Assert.False(FlowShopVerifier.Check(f,p,v.Makespan-1).Valid);                    // understated objective
        Assert.False(FlowShopVerifier.Check(f,p[..^1]).Valid);                              // missing job
        var dup=(int[])p.Clone();dup[0]=dup[1];Assert.False(FlowShopVerifier.Check(f,dup).Valid);
        var oob=(int[])p.Clone();oob[3]=20;Assert.False(FlowShopVerifier.Check(f,oob).Valid);
        Assert.True(FlowShopVerifier.LowerBound(f)>=1232);
    }
}

public sealed class VrptwTests
{
    private static Vrptw Tiny(int seed,int n)
    {
        var r=new Random(seed);int k=n+1;
        var due=Enumerable.Range(0,k).Select(i=>i==0?10000L:r.Next(200,2000)).ToArray();
        return new Vrptw{Name="t",Vehicles=r.Next(1,4),Capacity=r.Next(10,40),X=Enumerable.Range(0,k).Select(_=>r.Next(0,50)).ToArray(),
            Y=Enumerable.Range(0,k).Select(_=>r.Next(0,50)).ToArray(),Demand=Enumerable.Range(0,k).Select(i=>i==0?0:r.Next(1,10)).ToArray(),
            Ready=due.Select((d,i)=>i==0?0:Math.Max(0,d-r.Next(50,600))).ToArray(),Due=due,Service=Enumerable.Range(0,k).Select(i=>i==0?0L:r.Next(0,100)).ToArray()};
    }

    [Fact]
    public void IntegerSquareRootIsExact()
    {
        var r=new Random(7);
        for(int t=0;t<200000;t++){long v=t<1000?t:(long)(r.NextDouble()*4e12);var s=Vrptw.ISqrt(v);Assert.True(s*s<=v&&(s+1)*(s+1)>v);}
        Assert.Equal(1L<<31,Vrptw.ISqrt(1L<<62));
    }

    [Fact]
    public void AlnsSolutionsAreAlwaysExactlyFeasibleAndNeverBeatBruteForce()
    {
        for(int s=0;s<150;s++)
        {
            var p=Tiny(s,new Random(s).Next(1,7));
            var a=VrptwAlns.Solve(p,TimeSpan.FromMilliseconds(30),s);
            long? opt=BruteForce(p);
            if(a.Routes is null)continue;                                    // no complete solution found: not a claim
            var v=VrptwVerifier.Check(p,a.Routes,a.Distance);
            Assert.True(v.Valid,$"instance {s}: {v.Detail}");
            Assert.NotNull(opt);Assert.True(a.Distance>=opt);
        }
    }

    /// <summary>Exhaustive optimum over all ordered set partitions (tiny n only).</summary>
    private static long? BruteForce(Vrptw p)
    {
        int n=p.Nodes-1;long? best=null;var routes=new List<List<int>>();
        void Rec(int c)
        {
            if(c>n){var v=VrptwVerifier.Check(p,routes);if(v.Valid&&(best is null||v.Distance<best))best=v.Distance;return;}
            for(int ri=0;ri<routes.Count;ri++)for(int pos=0;pos<=routes[ri].Count;pos++){routes[ri].Insert(pos,c);Rec(c+1);routes[ri].RemoveAt(pos);}
            if(routes.Count<p.Vehicles){routes.Add([c]);Rec(c+1);routes.RemoveAt(routes.Count-1);}
        }
        Rec(1);return best;
    }

    [Fact]
    public void VerifierRejectsEveryKindOfViolation()
    {
        var p=new Vrptw{Name="v",Vehicles=2,Capacity=10,X=[0,3,0,0],Y=[0,4,5,1],Demand=[0,6,6,1],Ready=[0,0,0,0],Due=[1000,1000,1000,45],Service=[0,0,0,0]};
        Assert.Equal(50,p.D[0,1]);                                             // 10*5
        var ok=VrptwVerifier.Check(p,[[3,1],[2]]);Assert.True(ok.Valid,ok.Detail);
        Assert.False(VrptwVerifier.Check(p,[[3,1,2]]).Valid);                   // capacity 13 > 10
        Assert.False(VrptwVerifier.Check(p,[[1,3],[2]]).Valid);                 // customer 3 reached after its due time
        Assert.False(VrptwVerifier.Check(p,[[3,1]]).Valid);                     // customer 2 unserved
        Assert.False(VrptwVerifier.Check(p,[[3,1],[2],[2]]).Valid);             // visited twice
        Assert.False(VrptwVerifier.Check(p,[[3],[1],[2]]).Valid);               // 3 routes > 2 vehicles
        Assert.False(VrptwVerifier.Check(p,[[3,1],[2]],ok.Distance-1).Valid);   // understated distance
        Assert.False(VrptwVerifier.Check(p,[[0,1],[2,3]]).Valid);               // depot as customer
    }
}

public sealed class EvidenceTests
{
    [Fact]
    public void ClassificationUsesOnlyVerifiedFacts()
    {
        Assert.Equal(Evidence.NoSolutionWithinResources,Outcome.Classify("f","i","s",false,false,0,5,1,null,null,"").Evidence);
        Assert.Equal(Evidence.Invalid,Outcome.Classify("f","i","s",true,false,10,5,1,null,null,"").Evidence);
        Assert.Equal(Evidence.ExactFeasible,Outcome.Classify("f","i","s",true,true,10,null,1,null,null,"").Evidence);
        var g=Outcome.Classify("f","i","s",true,true,10,8,1,null,null,"");Assert.Equal(Evidence.CertifiedGap,g.Evidence);Assert.Equal(20.0,g.GapPercent);
        Assert.Equal(Evidence.ProvenOptimal,Outcome.Classify("f","i","s",true,true,10,10,1,null,null,"").Evidence);
        Assert.Throws<InvalidOperationException>(()=>Outcome.Classify("f","i","s",true,true,10,11,1,null,null,""));   // bound above a verified objective
        Assert.Null(Outcome.Classify("f","i","s",true,false,10,5,1,null,null,"").Objective);                            // invalid: no objective offered
    }
}

public sealed class SelectorTests
{
    private static ProblemFeatures F(string fam,RequiredEvidence req,string shape="s",long nnz=1000,bool dec=false,int cores=1)=>
        new(fam,shape,100,100,nnz,1,dec,10,cores,req);

    [Fact]
    public void AbstainsWhenNoRouteCanDeliverTheRequiredEvidence()
    {
        var s=new Selector();
        Assert.False(s.Decide(F("vrptw",RequiredEvidence.CertifiedGap)).Abstain);         // phase 6: certified ng-route bound exists
        Assert.True(s.Decide(new ProblemFeatures("jobshop","s",900,100,1000,1,false,10,1,RequiredEvidence.ProvenOptimal)).Abstain);
        Assert.False(s.Decide(F("vrptw",RequiredEvidence.ExactFeasible)).Abstain);
        Assert.True(s.Decide(F("mip",RequiredEvidence.ProvenOptimal,nnz:50_000)).Abstain);  // no proof route at this size
        var small=s.Decide(F("mip",RequiredEvidence.ProvenOptimal,nnz:1_000));
        Assert.False(small.Abstain);Assert.Equal("vipr+model-crosscheck",small.ProofRoute);
        Assert.Equal("soplex+safe-bound",s.Decide(F("lp",RequiredEvidence.ProvenOptimal)).ProofRoute);
        Assert.Equal("ProofOnly",Plan.StopRule);
        var par=s.Decide(F("mip",RequiredEvidence.ExactFeasible,cores:2));Assert.True(par.Parallel);Assert.Equal(1.0,par.Steps.Sum(x=>x.BudgetFraction),9);
        Assert.False(s.Decide(F("mip",RequiredEvidence.ExactFeasible,cores:1)).Parallel);
    }

    [Fact]
    public void LearnedLayerNeedsEnoughEvidenceAndFallsBackToFamilyLevel()
    {
        var s=new Selector{MinObservations=3};
        var obs=new List<Selector.Observation>();
        for(int i=0;i<2;i++){obs.Add(new("vrptw","R1",$"r{i}","ortools-routing-gls",1,100));obs.Add(new("vrptw","R1",$"r{i}","alns",1,110));}
        s.Train(obs);
        Assert.Null(s.Learned("vrptw","R1",["alns","ortools-routing-gls"]));                 // 2 < 3 observations
        s.Train([new("vrptw","R1","r9","ortools-routing-gls",1,100),new("vrptw","R1","r9","alns",1,120)]);
        Assert.Equal("ortools-routing-gls",s.Learned("vrptw","R1",["alns","ortools-routing-gls"]));
        Assert.Equal("ortools-routing-gls",s.Learned("vrptw","RC2",["alns","ortools-routing-gls"]));   // unseen group: family level
        Assert.Equal("ortools-routing-gls",s.Decide(F("vrptw",RequiredEvidence.ExactFeasible,"RC2")).Steps[0].Strategy);
        Assert.Null(s.Learned("flowshop","20x5",["neh+iterated-greedy"]));
    }
}

public sealed class VrptwBoundTests
{
    private static Vrptw Tiny(int seed,int n)
    {
        var r=new Random(seed);int k=n+1;
        var due=Enumerable.Range(0,k).Select(i=>i==0?5000L:r.Next(300,2000)).ToArray();
        return new Vrptw{Name="t"+seed,Vehicles=r.Next(1,4),Capacity=r.Next(10,40),X=Enumerable.Range(0,k).Select(_=>r.Next(0,50)).ToArray(),
            Y=Enumerable.Range(0,k).Select(_=>r.Next(0,50)).ToArray(),Demand=Enumerable.Range(0,k).Select(i=>i==0?0:r.Next(1,10)).ToArray(),
            Ready=due.Select((d,i)=>i==0?0:Math.Max(0,d-r.Next(100,900))).ToArray(),Due=due,Service=Enumerable.Range(0,k).Select(i=>i==0?0L:r.Next(0,60)).ToArray()};
    }
    private static long? Brute(Vrptw p)
    {
        int n=p.Nodes-1;long? best=null;var routes=new List<List<int>>();
        void Rec(int c)
        {
            if(c>n){var v=VrptwVerifier.Check(p,routes);if(v.Valid&&(best is null||v.Distance<best))best=v.Distance;return;}
            for(int ri=0;ri<routes.Count;ri++)for(int pos=0;pos<=routes[ri].Count;pos++){routes[ri].Insert(pos,c);Rec(c+1);routes[ri].RemoveAt(pos);}
            if(routes.Count<p.Vehicles){routes.Add([c]);Rec(c+1);routes.RemoveAt(routes.Count-1);}
        }
        Rec(1);return best;
    }

    [Fact]
    public void CertifiedBoundNeverExceedsTheBruteForceOptimumAndIsIndependentlyChecked()
    {
        int certified=0;
        for(int s=0;s<120;s++)
        {
            var p=Tiny(s,new Random(s).Next(1,7));var opt=Brute(p);
            var r=VrptwBound.Solve(p,[],TimeSpan.FromSeconds(5),ngSize:3);
            if(r.Cert is not {} c)continue;
            var chk=VrptwBoundChecker.Check(p,c,TimeSpan.FromSeconds(30));
            Assert.True(chk.Valid,chk.Detail);certified++;
            if(opt is {} o)Assert.True(c.BoundCeil<=o,$"instance {s}: bound {c.BoundCeil} > optimum {o}");
        }
        Assert.True(certified>80);
    }

    [Fact]
    public void CheckerRejectsTamperedCertificates()
    {
        var p=Tiny(3,6);var r=VrptwBound.Solve(p,[],TimeSpan.FromSeconds(5),ngSize:3);var c=r.Cert!;
        Assert.True(VrptwBoundChecker.Check(p,c,TimeSpan.FromSeconds(30)).Valid);
        // inflate every dual: the true minimum reduced cost drops, the claimed one does not -> must be rejected
        var inflated=c with{PiScaled=c.PiScaled.Select((v,i)=>i==0?0:v+50_000).ToArray()};
        inflated=inflated with{BoundCeil=VrptwBound.MakeCert(inflated.PiScaled,c.K,c.MinReducedCostScaled,c.NgSize).BoundCeil};
        Assert.False(VrptwBoundChecker.Check(p,inflated,TimeSpan.FromSeconds(30)).Valid);
        Assert.False(VrptwBoundChecker.Check(p,c with{MinReducedCostScaled=c.MinReducedCostScaled+1_000_000},TimeSpan.FromSeconds(30)).Valid);
        Assert.False(VrptwBoundChecker.Check(p,c with{K=c.K+1},TimeSpan.FromSeconds(30)).Valid);
        Assert.False(VrptwBoundChecker.Check(p,c with{BoundCeil=c.BoundCeil+1},TimeSpan.FromSeconds(30)).Valid);
        Assert.False(VrptwBoundChecker.Check(p,c with{PiScaled=c.PiScaled[..^1]},TimeSpan.FromSeconds(30)).Valid);
    }
}

public sealed class JobShopTests
{
    private static JobShop Random(int seed,int n,int m)
    {
        var r=new Random(seed);
        return new JobShop{Name="j",Jobs=n,Machines=m,Route=Enumerable.Range(0,n).Select(_=>Enumerable.Range(0,m).OrderBy(_=>r.Next()).ToArray()).ToArray(),
            Dur=Enumerable.Range(0,n).Select(_=>Enumerable.Range(0,m).Select(_=>r.Next(1,10)).ToArray()).ToArray()};
    }
    /// <summary>Exact optimum by enumerating every job order on every machine (semi-active schedules; cyclic orders skipped).</summary>
    private static long Brute(JobShop s)
    {
        var perms=Perms(s.Jobs).ToList();long best=long.MaxValue;var choice=new int[s.Machines];
        void Rec(int m)
        {
            if(m==s.Machines){var mk=Evaluate(s,choice.Select(c=>perms[c]).ToArray());if(mk<best)best=mk;return;}
            for(int c=0;c<perms.Count;c++){choice[m]=c;Rec(m+1);}
        }
        Rec(0);return best;
    }
    private static long Evaluate(JobShop s,int[][] order)
    {
        var start=s.Dur.Select(r=>new long[r.Length]).ToArray();var done=new bool[s.Jobs,s.Machines];var pos=new int[s.Machines];var nextOp=new int[s.Jobs];
        var jobEnd=new long[s.Jobs];var macEnd=new long[s.Machines];int left=s.Jobs*s.Machines;
        while(left>0)
        {
            bool progress=false;
            for(int m=0;m<s.Machines;m++)
            {
                if(pos[m]>=s.Jobs)continue;int j=order[m][pos[m]];
                if(nextOp[j]<s.Machines&&s.Route[j][nextOp[j]]==m)
                {var t=Math.Max(jobEnd[j],macEnd[m]);start[j][nextOp[j]]=t;jobEnd[j]=macEnd[m]=t+s.Dur[j][nextOp[j]];nextOp[j]++;pos[m]++;left--;progress=true;}
            }
            if(!progress)return long.MaxValue;   // cyclic orders: infeasible combination
        }
        var v=JobShopVerifier.Check(s,start);Assert.True(v.Valid,v.Detail);return v.Makespan;
    }
    private static IEnumerable<int[]> Perms(int n){var a=Enumerable.Range(0,n).ToArray();IEnumerable<int[]> R(int k){if(k==n){yield return (int[])a.Clone();yield break;}for(int i=k;i<n;i++){(a[k],a[i])=(a[i],a[k]);foreach(var p in R(k+1))yield return p;(a[k],a[i])=(a[i],a[k]);}}return R(0);}

    [Fact]
    public void LowerBoundNeverExceedsTheBruteForceOptimumAndSolversAreVerified()
    {
        for(int s=0;s<150;s++)
        {
            var r=new Random(s);var js=Random(s,r.Next(1,4),r.Next(1,4));var opt=Brute(js);
            Assert.True(JobShopVerifier.LowerBound(js)<=opt,$"instance {s}");
            var d=JobShopSolvers.Dispatch(js);var vd=JobShopVerifier.Check(js,d.Start!,d.Makespan);Assert.True(vd.Valid,vd.Detail);Assert.True(vd.Makespan>=opt);
            var c=JobShopSolvers.CpSat(js,5,1);var vc=JobShopVerifier.Check(js,c.Start!,c.Makespan);Assert.True(vc.Valid);Assert.Equal(opt,vc.Makespan);
        }
    }

    [Fact]
    public void VerifierRejectsTamperedSchedules()
    {
        var js=Random(4,4,3);var d=JobShopSolvers.Dispatch(js);var st=d.Start!;
        Assert.True(JobShopVerifier.Check(js,st).Valid);
        long[][] Copy()=>st.Select(x=>(long[])x.Clone()).ToArray();
        var a=Copy();a[0][1]=a[0][0];Assert.False(JobShopVerifier.Check(js,a).Valid);                 // precedence
        var b=Copy();b[0][0]=-1;Assert.False(JobShopVerifier.Check(js,b).Valid);                      // negative start
        Assert.False(JobShopVerifier.Check(js,st,d.Makespan!.Value-1).Valid);                          // understated makespan
        Assert.False(JobShopVerifier.Check(js,st[..^1]).Valid);                                         // missing job
        // overlap: move one operation onto another's start on the same machine
        int mch=js.Route[0][0];int j2=Enumerable.Range(1,js.Jobs-1).First(j=>js.Route[j].Contains(mch));
        var c=Copy();int k2=Array.IndexOf(js.Route[j2],mch);var shift=c[0][0]-c[j2][k2];for(int k=0;k<js.Machines;k++)c[j2][k]+=shift<0?0:shift;
        if(c[j2][k2]==c[0][0])Assert.False(JobShopVerifier.Check(js,c).Valid);
    }
}

public sealed class RosterTests
{
    private static long Brute(Roster r)
    {
        var a=Enumerable.Range(0,r.E).Select(_=>new int[r.D]).ToArray();long best=long.MaxValue;int cells=r.E*r.D;
        void Rec(int k)
        {
            if(k==cells){var v=RosterVerifier.Check(r,a);if(v.Valid&&v.Cost<best)best=v.Cost;return;}
            int e=k/r.D,d=k%r.D;for(int s=-1;s<r.S;s++){a[e][d]=s;Rec(k+1);}
        }
        Rec(0);return best;
    }

    [Fact]
    public void BoundNeverExceedsTheBruteForceOptimumAndCpSatReachesIt()
    {
        for(int s=0;s<60;s++)
        {
            var rr=new Random(s);var r=Roster.Generate("t",rr.Next(1,4),rr.Next(1,4),s);var opt=Brute(r);
            Assert.True(RosterVerifier.LowerBound(r)<=opt,$"instance {s}");
            var lpb=RosterBound.Certify(r);Assert.NotNull(lpb.Bound);Assert.True(lpb.Bound<=opt,$"instance {s}: LP safe bound {lpb.Bound} > optimum {opt}");
            var c=RosterSolvers.CpSat(r,10,1);var v=RosterVerifier.Check(r,c.Assign!,c.Cost);Assert.True(v.Valid,v.Detail);Assert.Equal(opt,v.Cost);
            var g=RosterSolvers.Greedy(r);var vg=RosterVerifier.Check(r,g.Assign!);Assert.True(vg.Valid,vg.Detail);Assert.True(vg.Cost>=opt);
        }
    }

    [Fact]
    public void VerifierRejectsEveryRuleViolation()
    {
        var r=Roster.Generate("v",6,7,3);var g=RosterSolvers.Greedy(r);var a=g.Assign!;Assert.True(RosterVerifier.Check(r,a).Valid);
        int[][] C()=>a.Select(x=>(int[])x.Clone()).ToArray();
        int e0=Enumerable.Range(0,r.E).First(e=>Enumerable.Range(0,r.D).Any(d=>!r.Unavailable[e,d]));
        var un=Enumerable.Range(0,r.E).SelectMany(e=>Enumerable.Range(0,r.D).Where(d=>r.Unavailable[e,d]).Select(d=>(e,d))).FirstOrDefault((-1,-1));
        if(un.Item1>=0){var b=C();b[un.Item1][un.Item2]=1;Assert.False(RosterVerifier.Check(r,b).Valid);}           // unavailable
        var c=C();c[e0]=Enumerable.Repeat(-1,r.D).ToArray();
        int d1=Enumerable.Range(1,r.D-1).First(d=>!r.Unavailable[e0,d-1]&&!r.Unavailable[e0,d]);c[e0][d1-1]=r.S-1;c[e0][d1]=0;
        Assert.False(RosterVerifier.Check(r,c).Valid);                                                                  // early after night
        var dd=C();dd[e0]=Enumerable.Range(0,r.D).Select(d=>r.Unavailable[e0,d]?-1:1).ToArray();
        if(dd[e0].Count(x=>x>=0)>r.MaxDays)Assert.False(RosterVerifier.Check(r,dd).Valid);                             // too many days
        var o=C();o[0][0]=7;Assert.False(RosterVerifier.Check(r,o).Valid);                                               // shift out of range
        Assert.False(RosterVerifier.Check(r,a,RosterVerifier.Check(r,a).Cost-1).Valid);                                  // understated cost
        Assert.False(RosterVerifier.Check(r,a[..^1]).Valid);
    }
}
