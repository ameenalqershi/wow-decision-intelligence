using Google.OrTools.Sat;

namespace WowDi.Research.Families;

/// <summary>Flexible job shop (FJSP) with the industrial side constraints of phase 7: each operation may run on one of
/// several machines (own duration and cost per machine), sequence-dependent setup times by product family per machine,
/// machine downtime windows (breakdowns, maintenance), a shared resource (operators) with limited capacity, job
/// release dates, due dates and priority weights. Objective: makespan or weighted tardiness (chosen by the request).</summary>
public sealed class Fjsp
{
    public sealed record Alt(int Machine,int Duration,int Cost=0,int Operators=0);
    public required string Name{get;init;}
    public required int Machines{get;init;}
    /// <summary>Ops[j][k] = alternatives of the k-th operation of job j (precedence k-1 -> k).</summary>
    public required Alt[][][] Ops{get;init;}
    public int[] Release{get;init;}=[];public int[] Due{get;init;}=[];public int[] Weight{get;init;}=[];
    /// <summary>Product family of each job; Setup[m][a][b] = setup time on machine m between a job of family a and one of family b.</summary>
    public int[] Family{get;init;}=[];public int[][][]? Setup{get;init;}
    /// <summary>(machine, start, end): the machine cannot process anything in [start, end).</summary>
    public (int Machine,int Start,int End)[] Downtime{get;init;}=[];
    public int OperatorCapacity{get;init;}=int.MaxValue;
    public bool WeightedTardiness{get;init;}
    /// <summary>Multi-objective (phase 7): weights of (makespan, weighted tardiness, processing cost) supplied by the requester.
    /// null = the single objective selected by <see cref="WeightedTardiness"/>. The engine never chooses priorities.</summary>
    public (long Makespan,long Tardiness,long Cost)? Weights{get;init;}
    /// <summary>Hard limits per objective (management caps, also used by the epsilon-constraint Pareto method).</summary>
    public long? CapMakespan{get;init;}
    public long? CapTardiness{get;init;}
    public long? CapCost{get;init;}
    public (long M,long T,long C) W=>Weights??(WeightedTardiness?(0,1,0):(1,0,0));
    public Fjsp With((long,long,long)? weights,long? capM=null,long? capT=null,long? capC=null)=>new()
    {Name=Name,Machines=Machines,Ops=Ops,Release=Release,Due=Due,Weight=Weight,Family=Family,Setup=Setup,Downtime=Downtime,OperatorCapacity=OperatorCapacity,
     WeightedTardiness=WeightedTardiness,Weights=weights,CapMakespan=capM,CapTardiness=capT,CapCost=capC};
    public int Jobs=>Ops.Length;
    public int Rel(int j)=>Release.Length==0?0:Release[j];
    public int SetupTime(int m,int ja,int jb)=>Setup is null||Family.Length==0?0:Setup[m][Family[ja]][Family[jb]];

    /// <summary>Brandimarte-format text: first line "jobs machines [average flexibility]"; then per job: #operations and,
    /// per operation, #alternatives followed by (machine, duration) pairs. <paramref name="zeroBased"/>: machine indices
    /// start at 0 (SchedulingLab copy) or at 1 (original files).</summary>
    public static Fjsp Parse(string name,string text,bool zeroBased)
    {
        var lines=text.Replace("\r","").Split('\n',StringSplitOptions.RemoveEmptyEntries);
        var head=lines[0].Split((char[])[' ','\t'],StringSplitOptions.RemoveEmptyEntries);int n=int.Parse(head[0],System.Globalization.CultureInfo.InvariantCulture),m=int.Parse(head[1],System.Globalization.CultureInfo.InvariantCulture);
        var tok=string.Join(' ',lines.Skip(1)).Split((char[])[' ','\t'],StringSplitOptions.RemoveEmptyEntries).Select(x=>int.Parse(x,System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        int i=0;var ops=new Alt[n][][];
        for(int j=0;j<n;j++){int k=tok[i++];ops[j]=new Alt[k][];for(int o=0;o<k;o++){int a=tok[i++];ops[j][o]=new Alt[a];for(int q=0;q<a;q++){int mm=tok[i++]-(zeroBased?0:1),d=tok[i++];
            if(mm<0||mm>=m)throw new FormatException($"job {j} op {o}: machine {mm} outside 0..{m-1}");ops[j][o][q]=new(mm,d);}}}
        if(i!=tok.Length)throw new FormatException($"{tok.Length-i} trailing tokens");
        return new Fjsp{Name=name,Machines=m,Ops=ops};
    }

    /// <summary>Seeded synthetic plant: machines of different speed/cost, families with setups, downtime, operators.</summary>
    public static Fjsp Generate(string name,int jobs,int machines,int opsPerJob,int seed,bool industrial=true)
    {
        var r=new Random(seed);var speed=Enumerable.Range(0,machines).Select(_=>0.7+0.6*r.NextDouble()).ToArray();
        var ops=Enumerable.Range(0,jobs).Select(_=>Enumerable.Range(0,opsPerJob).Select(_=>
        {
            int baseD=5+r.Next(20);var ms=Enumerable.Range(0,machines).OrderBy(_=>r.Next()).Take(1+r.Next(Math.Min(3,machines))).ToArray();
            return ms.Select(mm=>new Alt(mm,Math.Max(1,(int)Math.Round(baseD*speed[mm])),(int)Math.Round(baseD*(2-speed[mm])*3),industrial&&r.NextDouble()<0.5?1:0)).ToArray();
        }).ToArray()).ToArray();
        if(!industrial)return new Fjsp{Name=name,Machines=machines,Ops=ops};
        int fams=3;var setup=Enumerable.Range(0,machines).Select(_=>Enumerable.Range(0,fams).Select(a=>Enumerable.Range(0,fams).Select(b=>a==b?0:2+r.Next(6)).ToArray()).ToArray()).ToArray();
        int horizon=jobs*opsPerJob*12/machines;
        return new Fjsp{Name=name,Machines=machines,Ops=ops,Release=Enumerable.Range(0,jobs).Select(_=>r.Next(horizon/4)).ToArray(),
            Due=Enumerable.Range(0,jobs).Select(_=>horizon/2+r.Next(horizon)).ToArray(),Weight=Enumerable.Range(0,jobs).Select(_=>1+r.Next(3)).ToArray(),
            Family=Enumerable.Range(0,jobs).Select(_=>r.Next(fams)).ToArray(),Setup=setup,
            Downtime=[(r.Next(machines),horizon/3,horizon/3+10),(r.Next(machines),horizon/2,horizon/2+8)],OperatorCapacity=Math.Max(1,machines/2)};
    }
}

/// <summary>Schedule: for every operation the chosen alternative (index into Ops[j][k]) and its start time.</summary>
public sealed record FjspSchedule(int[][] Choice,long[][] Start);

public static class FjspVerifier
{
    public sealed record Verdict(bool Valid,long Makespan,long WeightedTardiness,long Cost,string Detail);
    public static long Objective(Fjsp f,Verdict v){var w=f.W;return checked(w.M*v.Makespan+w.T*v.WeightedTardiness+w.C*v.Cost);}

    /// <summary>Independent check of every rule: shape, alternative eligibility, release dates, job precedence, machine
    /// capacity including sequence-dependent setups, downtime windows, operator capacity; recomputes all objectives.</summary>
    public static Verdict Check(Fjsp f,FjspSchedule s)
    {
        if(s.Choice is null||s.Start is null||s.Choice.Length!=f.Jobs||s.Start.Length!=f.Jobs)return Bad("shape");
        var onM=Enumerable.Range(0,f.Machines).Select(_=>new List<(long S,long E,int J)>()).ToArray();var ev=new List<(long T,int D)>();
        long mk=0,wt=0,cost=0;
        for(int j=0;j<f.Jobs;j++)
        {
            if(s.Choice[j] is null||s.Start[j] is null||s.Choice[j].Length!=f.Ops[j].Length||s.Start[j].Length!=f.Ops[j].Length)return Bad($"job {j}: shape");
            long prevEnd=f.Rel(j);
            for(int k=0;k<f.Ops[j].Length;k++)
            {
                var c=s.Choice[j][k];if(c<0||c>=f.Ops[j][k].Length)return Bad($"job {j} op {k}: alternative {c} does not exist");
                var a=f.Ops[j][k][c];var st=s.Start[j][k];
                if(st<prevEnd)return Bad(k==0?$"job {j} starts at {st} before its release {f.Rel(j)}":$"job {j} op {k} starts before op {k-1} ends");
                var en=st+a.Duration;prevEnd=en;cost+=a.Cost;
                onM[a.Machine].Add((st,en,j));
                foreach(var (dm,ds,de) in f.Downtime)if(dm==a.Machine&&st<de&&ds<en&&a.Duration>0)return Bad($"job {j} op {k} overlaps downtime of machine {dm} [{ds},{de})");
                if(a.Operators>0){ev.Add((st,a.Operators));ev.Add((en,-a.Operators));}
            }
            mk=Math.Max(mk,prevEnd);
            if(f.Due.Length>0)wt+=(long)(f.Weight.Length==0?1:f.Weight[j])*Math.Max(0,prevEnd-f.Due[j]);
        }
        for(int m=0;m<f.Machines;m++)
        {
            var o=onM[m].OrderBy(x=>x.S).ThenBy(x=>x.E).ToList();
            for(int i=1;i<o.Count;i++)
            {
                long need=o[i-1].E+f.SetupTime(m,o[i-1].J,o[i].J);
                if(o[i].S<need)return Bad($"machine {m}: job {o[i].J} starts at {o[i].S} before job {o[i-1].J} ends + setup ({need})");
            }
        }
        if(f.OperatorCapacity!=int.MaxValue)
        {
            long use=0;foreach(var (t,d) in ev.OrderBy(e=>e.T).ThenBy(e=>e.D))   // releases before acquisitions at equal times
            {use+=d;if(use>f.OperatorCapacity)return Bad($"operators: {use} needed at time {t} > capacity {f.OperatorCapacity}");}
        }
        if(f.CapMakespan is {} cm&&mk>cm)return Bad($"makespan {mk} exceeds the requested limit {cm}");
        if(f.CapTardiness is {} ct&&wt>ct)return Bad($"weighted tardiness {wt} exceeds the requested limit {ct}");
        if(f.CapCost is {} cc&&cost>cc)return Bad($"cost {cost} exceeds the requested limit {cc}");
        return new(true,mk,wt,cost,"ok");
        static Verdict Bad(string why)=>new(false,0,0,0,why);
    }

    /// <summary>Valid lower bounds (makespan): job bound max_j(release + sum of shortest alternatives), and the machine
    /// workload bound ceil(sum of shortest alternatives / machines) (downtime and setups ignored: a relaxation).
    /// Weighted tardiness: sum_j w_j max(0, release + shortest work - due).</summary>
    public static long LowerBound(Fjsp f)
    {
        var work=Enumerable.Range(0,f.Jobs).Select(j=>(long)f.Ops[j].Sum(o=>o.Min(a=>a.Duration))).ToArray();
        long tB=f.Due.Length==0?0:Enumerable.Range(0,f.Jobs).Sum(j=>(long)(f.Weight.Length==0?1:f.Weight[j])*Math.Max(0,f.Rel(j)+work[j]-f.Due[j]));
        long jobB=Enumerable.Range(0,f.Jobs).Max(j=>f.Rel(j)+work[j]);
        long loadB=(work.Sum()+f.Machines-1)/f.Machines+(f.Release.Length==0?0:f.Release.Min());
        // machine-subset bound (phase 8): operations whose every alternative lies in a set S of machines must all be
        // processed on S, each at least its shortest duration within S; S cannot start them before the earliest release
        // of their jobs, so makespan >= min release + ceil(work_S / |S|). Valid for every schedule; |S| = 1 and 2.
        long subsetB=0;
        var opsMach=f.Ops.SelectMany((o,j)=>o.Select(op=>(J:j,M:op.Select(a=>a.Machine).Distinct().ToArray(),Min:(long)op.Min(a=>a.Duration)))).ToList();
        for(int a=0;a<f.Machines;a++)for(int b=a;b<f.Machines;b++)
        {
            var inS=opsMach.Where(o=>o.M.All(m=>m==a||m==b)).ToList();if(inS.Count==0)continue;
            int size=a==b?1:2;long work2=inS.Sum(o=>o.Min);long rel=inS.Min(o=>(long)f.Rel(o.J));
            subsetB=Math.Max(subsetB,rel+(work2+size-1)/size);
        }
        long cB=f.Ops.Sum(o=>o.Sum(op=>(long)op.Min(a=>a.Cost)));
        long wlB=(f.Release.Length==0?0:f.Release.Min())+FjspBounds.WeightedLoadBound(f).Bound;
        var w=f.W;return w.M*Math.Max(Math.Max(Math.Max(jobB,loadB),subsetB),wlB)+w.T*tB+w.C*cB;   // each component bound is valid, so is their weighted sum (w >= 0)
    }
}

public static class FjspBounds
{
    /// <summary>Phase 9 weighted machine-load bound. For ANY non-negative integer machine weights v (not all zero):
    ///   makespan ≥ ceil( Σ_ops min_{eligible m} p(op,m)·v_m / Σ_m v_m ),
    /// because Σ_m v_m·load_m ≥ Σ_ops min_m p·v_m and Σ_m v_m·load_m ≤ (Σ_m v_m)·makespan. This is weak duality of the
    /// fractional assignment LP (min C: each operation assigned to eligible machines, every machine load ≤ C), so it dominates
    /// the plain load bound (v = 1) and the subset bounds (v = indicator of S). The weights are searched heuristically
    /// (multiplicative updates towards machines that the cheapest assignment overloads); validity never depends on the search:
    /// the bound is recomputed exactly in integers for the returned weights, which are part of the certificate.</summary>
    public static (long Bound,long[] Weights) WeightedLoadBound(Fjsp f,int iterations=400)
    {
        var ops=f.Ops.SelectMany(o=>o).Select(op=>op.GroupBy(a=>a.Machine).Select(g=>(M:g.Key,P:(long)g.Min(a=>a.Duration))).ToArray()).ToArray();
        long Eval(long[] v)
        {
            long tot=v.Sum();if(tot<=0)return 0;
            System.Numerics.BigInteger num=0;
            foreach(var op in ops)num+=op.Min(a=>(System.Numerics.BigInteger)a.P*v[a.M]);
            return (long)((num+tot-1)/tot);
        }
        var x=Enumerable.Repeat(1.0,f.Machines).ToArray();long best=0;long[] bestW=Enumerable.Repeat(1L,f.Machines).ToArray();
        for(int it=0;it<iterations;it++)
        {
            var sum=x.Sum();var v=x.Select(z=>Math.Max(0L,(long)Math.Round(z/sum*10_000))).ToArray();
            if(v.Sum()>0){var b=Eval(v);if(b>best){best=b;bestW=v;}}
            // load of the cheapest assignment under the current weights; raise the weight of overloaded machines
            var load=new double[f.Machines];
            foreach(var op in ops){var a=op.MinBy(a=>a.P*x[a.M]);load[a.M]+=a.P;}
            var avg=load.Average();if(avg<=0)break;
            var step=0.5/Math.Sqrt(it+1);
            for(int m=0;m<f.Machines;m++)x[m]*=Math.Exp(step*(load[m]-avg)/avg);
        }
        best=Math.Max(best,Eval(Enumerable.Repeat(1L,f.Machines).ToArray()));
        return (best,bestW);
    }

    /// <summary>Independent re-check of a weighted-load certificate (any weights): recomputes the bound from the instance.</summary>
    public static long Check(Fjsp f,long[] weights)
    {
        if(weights.Length!=f.Machines||weights.Any(v=>v<0)||weights.Sum()==0)throw new ArgumentException("weights");
        System.Numerics.BigInteger num=0;
        foreach(var op in f.Ops.SelectMany(o=>o))num+=op.Min(a=>(System.Numerics.BigInteger)a.Duration*weights[a.Machine]);
        var tot=weights.Sum();return (long)((num+tot-1)/tot);
    }
}

public static class FjspSolvers
{
    public sealed record Result(string Status,FjspSchedule? Schedule,long? Objective,long? EngineBound,double Seconds);

    /// <summary>Earliest-completion-time list scheduling (a common shop-floor rule): repeatedly take the ready operation
    /// whose best alternative finishes first (ties: higher weight, earlier due), respecting every side constraint.
    /// <paramref name="fixedOps"/> keeps already started/frozen operations exactly where they are (replanning).</summary>
    public static Result Dispatch(Fjsp f,Dictionary<(int J,int K),(int Choice,long Start)>? fixedOps=null,long notBefore=0)
    {
        var sw=System.Diagnostics.Stopwatch.StartNew();
        var choice=f.Ops.Select(o=>new int[o.Length]).ToArray();var start=f.Ops.Select(o=>new long[o.Length]).ToArray();
        var busy=Enumerable.Range(0,f.Machines).Select(_=>new List<(long S,long E,int J)>()).ToArray();var opsUse=new List<(long S,long E,int U)>();
        var next=new int[f.Jobs];var ready=Enumerable.Range(0,f.Jobs).Select(j=>(long)f.Rel(j)).ToArray();
        void Place(int j,int k,int c,long st){var a=f.Ops[j][k][c];choice[j][k]=c;start[j][k]=st;busy[a.Machine].Add((st,st+a.Duration,j));if(a.Operators>0)opsUse.Add((st,st+a.Duration,a.Operators));ready[j]=st+a.Duration;next[j]=k+1;}
        if(fixedOps is not null)
            for(int j=0;j<f.Jobs;j++)for(int k=0;k<f.Ops[j].Length&&fixedOps.TryGetValue((j,k),out var fx);k++)Place(j,k,fx.Choice,fx.Start);
        for(int j=0;j<f.Jobs;j++)ready[j]=Math.Max(ready[j],next[j]<f.Ops[j].Length?notBefore:0);
        int left=f.Ops.Sum(o=>o.Length)-next.Sum();
        while(left>0)
        {
            (int J,int C,long S,long E)? best=null;
            for(int j=0;j<f.Jobs;j++)
            {
                if(next[j]>=f.Ops[j].Length)continue;var k=next[j];
                for(int c=0;c<f.Ops[j][k].Length;c++)
                {
                    var st=Earliest(f,busy,opsUse,j,f.Ops[j][k][c],ready[j]);var en=st+f.Ops[j][k][c].Duration;
                    if(best is null||en<best.Value.E||en==best.Value.E&&Pri(j)>Pri(best.Value.J))best=(j,c,st,en);
                }
            }
            var b=best!.Value;Place(b.J,next[b.J],b.C,b.S);left--;
        }
        var sch=new FjspSchedule(choice,start);var v=FjspVerifier.Check(f,sch);
        return new("rule",sch,v.Valid?FjspVerifier.Objective(f,v):null,null,sw.Elapsed.TotalSeconds);
        double Pri(int j)=>(f.Weight.Length==0?1:f.Weight[j])*1e6-(f.Due.Length==0?0:f.Due[j]);
    }

    static long Earliest(Fjsp f,List<(long S,long E,int J)>[] busy,List<(long S,long E,int U)> opsUse,int j,Fjsp.Alt a,long t0)
    {
        var t=t0;
        for(int guard=0;guard<100_000;guard++)
        {
            long need=t;
            foreach(var (s,e,jj) in busy[a.Machine])
            {
                // the new operation must keep the setup gap to its neighbours in either order
                if(t<e+f.SetupTime(a.Machine,jj,j)&&s<t+a.Duration+f.SetupTime(a.Machine,j,jj))need=Math.Max(need,e+f.SetupTime(a.Machine,jj,j));
            }
            foreach(var (dm,ds,de) in f.Downtime)if(dm==a.Machine&&t<de&&ds<t+a.Duration&&a.Duration>0)need=Math.Max(need,de);
            if(a.Operators>0&&f.OperatorCapacity!=int.MaxValue)
            {
                // operator usage over [t, t+d): find the first time it would exceed capacity and move past that interval's end
                var overl=opsUse.Where(u=>u.S<t+a.Duration&&t<u.E).ToList();
                var pts=overl.Select(u=>Math.Max(u.S,t)).Append(t).Distinct();
                foreach(var p in pts){var use=overl.Where(u=>u.S<=p&&p<u.E).Sum(u=>u.U)+a.Operators;if(use>f.OperatorCapacity){need=Math.Max(need,overl.Where(u=>u.S<=p&&p<u.E).Min(u=>u.E));break;}}
            }
            if(need==t)return t;t=need;
        }
        throw new InvalidOperationException("no feasible start found");
    }

    /// <summary>CP-SAT model: optional interval per alternative, exactly one per operation, precedence + release, per
    /// machine a circuit over present intervals with sequence-dependent setups (and downtime as fixed intervals), a
    /// cumulative for operators. The engine's bound is recorded as a claim only.</summary>
    public static Result CpSat(Fjsp f,double seconds,int workers,int seed=1,FjspSchedule? hint=null,Dictionary<(int J,int K),(int Choice,long Start)>? fixedOps=null,long notBefore=0,
        Action<FjspSchedule,long>? onSolution=null)
    {
        var sw=System.Diagnostics.Stopwatch.StartNew();var md=new CpModel();
        long horizon=f.Ops.Sum(o=>o.Sum(op=>(long)op.Max(a=>a.Duration)))+(f.Release.Length==0?0:f.Release.Max())+f.Downtime.Sum(d=>(long)(d.End-d.Start))
            +(f.Setup is null?0:f.Ops.Sum(o=>o.Length)*(long)f.Setup.Max(m=>m.Max(r=>r.Max())))+notBefore;
        var st=new IntVar[f.Jobs][];var en=new IntVar[f.Jobs][];var pres=new BoolVar[f.Jobs][][];
        var perM=Enumerable.Range(0,f.Machines).Select(_=>new List<(IntVar S,IntVar E,BoolVar P,int J,int Dur)>()).ToArray();
        var demands=new List<(IntervalVar I,int U)>();var costTerms=new List<LinearExpr>();
        for(int j=0;j<f.Jobs;j++)
        {
            int K=f.Ops[j].Length;st[j]=new IntVar[K];en[j]=new IntVar[K];pres[j]=new BoolVar[K][];
            for(int k=0;k<K;k++)
            {
                st[j][k]=md.NewIntVar(0,horizon,"");en[j][k]=md.NewIntVar(0,horizon,"");
                if(k==0)md.Add(st[j][0]>=f.Rel(j));else md.Add(st[j][k]>=en[j][k-1]);
                var alts=f.Ops[j][k];pres[j][k]=new BoolVar[alts.Length];
                for(int c=0;c<alts.Length;c++)
                {
                    var p=pres[j][k][c]=md.NewBoolVar("");var a=alts[c];
                    md.Add(en[j][k]==st[j][k]+a.Duration).OnlyEnforceIf(p);
                    var iv=md.NewOptionalIntervalVar(st[j][k],a.Duration,en[j][k],p,"");
                    perM[a.Machine].Add((st[j][k],en[j][k],p,j,a.Duration));
                    if(a.Operators>0)demands.Add((iv,a.Operators));
                    foreach(var (dm,ds,de) in f.Downtime)if(dm==a.Machine&&a.Duration>0)
                    {   // either ends before the downtime or starts after it
                        var before=md.NewBoolVar("");md.Add(en[j][k]<=ds).OnlyEnforceIf([p,before]);md.Add(st[j][k]>=de).OnlyEnforceIf([p,before.Not()]);
                    }
                }
                md.AddExactlyOne(pres[j][k]);
                if(fixedOps is not null&&fixedOps.TryGetValue((j,k),out var fx)){md.Add(pres[j][k][fx.Choice]==1);md.Add(st[j][k]==fx.Start);}
                else if(notBefore>0)md.Add(st[j][k]>=notBefore);
            }
        }
        bool setups=f.Setup is not null&&f.Family.Length>0&&f.Setup.Any(m=>m.Any(r=>r.Any(v=>v!=0)));
        if(!setups)
        {   // no sequence-dependent setups: the standard (much stronger) NoOverlap model; downtime as fixed intervals
            var ivs=Enumerable.Range(0,f.Machines).Select(_=>new List<IntervalVar>()).ToArray();
            for(int j=0;j<f.Jobs;j++)for(int k=0;k<f.Ops[j].Length;k++)for(int c=0;c<f.Ops[j][k].Length;c++)
            {var a=f.Ops[j][k][c];if(a.Duration>0)ivs[a.Machine].Add(md.NewOptionalIntervalVar(st[j][k],a.Duration,en[j][k],pres[j][k][c],""));}
            foreach(var (dm,ds,de) in f.Downtime)ivs[dm].Add(md.NewIntervalVar(md.NewConstant(ds),de-ds,md.NewConstant(de),""));
            foreach(var l in ivs)if(l.Count>1)md.AddNoOverlap(l);
        }
        for(int m=0;setups&&m<f.Machines;m++)
        {
            var l=perM[m];if(l.Count==0)continue;
            // circuit over node 0 (depot) and one node per alternative on this machine; skipped nodes take their self-loop
            var arcs=new List<(int,int,ILiteral)>();
            for(int a=0;a<l.Count;a++)
            {
                arcs.Add((a+1,a+1,l[a].P.Not()));
                var first=md.NewBoolVar("");arcs.Add((0,a+1,first));var last=md.NewBoolVar("");arcs.Add((a+1,0,last));
                for(int b=0;b<l.Count;b++)
                {
                    if(a==b)continue;var lit=md.NewBoolVar("");arcs.Add((a+1,b+1,lit));
                    md.Add(l[b].S>=l[a].E+f.SetupTime(m,l[a].J,l[b].J)).OnlyEnforceIf(lit);
                }
            }
            arcs.Add((0,0,md.NewBoolVar("")));   // empty machine
            var circ=md.AddCircuit();foreach(var (a,b,lit) in arcs)circ.AddArc(a,b,lit);
        }
        if(demands.Count>0&&f.OperatorCapacity!=int.MaxValue)
        {var cum=md.AddCumulative(f.OperatorCapacity);foreach(var (iv,u) in demands)cum.AddDemand(iv,u);}
        IntVar obj;var wts=f.W;
        if(f.Weights is not null||f.CapMakespan is not null||f.CapTardiness is not null||f.CapCost is not null)
        {   // weighted sum of exact components (+ caps): makespan, weighted tardiness, processing cost
            var mkv=md.NewIntVar(0,horizon,"");md.AddMaxEquality(mkv,Enumerable.Range(0,f.Jobs).Select(j=>en[j][^1]));
            var tt=new List<LinearExpr>();
            for(int j=0;j<f.Jobs&&f.Due.Length>0;j++)
            {var late=md.NewIntVar(-horizon,horizon,"");md.Add(late==en[j][^1]-f.Due[j]);var t=md.NewIntVar(0,horizon,"");md.AddMaxEquality(t,[late,md.NewConstant(0)]);tt.Add(t*(f.Weight.Length==0?1:f.Weight[j]));}
            long maxCost=f.Ops.Sum(o=>o.Sum(op=>(long)op.Max(a=>a.Cost)));
            var tv=md.NewIntVar(0,horizon*f.Jobs*1000,"");md.Add(tv==(tt.Count==0?LinearExpr.Constant(0):LinearExpr.Sum(tt)));
            var cv=md.NewIntVar(0,maxCost,"");
            md.Add(cv==LinearExpr.Sum(Enumerable.Range(0,f.Jobs).SelectMany(j=>Enumerable.Range(0,f.Ops[j].Length).SelectMany(k=>Enumerable.Range(0,f.Ops[j][k].Length).Select(c=>pres[j][k][c]*f.Ops[j][k][c].Cost)))));
            if(f.CapMakespan is {} cm)md.Add(mkv<=cm);if(f.CapTardiness is {} ct)md.Add(tv<=ct);if(f.CapCost is {} cc)md.Add(cv<=cc);
            obj=md.NewIntVar(0,long.MaxValue/4,"");md.Add(obj==mkv*wts.M+tv*wts.T+cv*wts.C);
        }
        else if(f.WeightedTardiness)
        {
            var terms=new List<LinearExpr>();
            for(int j=0;j<f.Jobs;j++)
            {   // exact tardiness max(0, C_j - d_j): a mere lower bound would let a time-limited incumbent over-report its objective
                var late=md.NewIntVar(-horizon,horizon,"");md.Add(late==en[j][^1]-f.Due[j]);
                var t=md.NewIntVar(0,horizon,"");md.AddMaxEquality(t,[late,md.NewConstant(0)]);terms.Add(t*(f.Weight.Length==0?1:f.Weight[j]));
            }
            obj=md.NewIntVar(0,horizon*f.Jobs*10,"");md.Add(obj==LinearExpr.Sum(terms));
        }
        else{obj=md.NewIntVar(0,horizon,"");md.AddMaxEquality(obj,Enumerable.Range(0,f.Jobs).Select(j=>en[j][^1]));}
        md.Minimize(obj);
        if(hint is not null)
            for(int j=0;j<f.Jobs;j++)for(int k=0;k<f.Ops[j].Length;k++){md.AddHint(st[j][k],hint.Start[j][k]);for(int c=0;c<f.Ops[j][k].Length;c++)md.AddHint(pres[j][k][c],hint.Choice[j][k]==c?1:0);}
        var left=Math.Max(0.05,seconds-sw.Elapsed.TotalSeconds);
        var solver=new CpSolver{StringParameters=$"max_time_in_seconds:{left.ToString(System.Globalization.CultureInfo.InvariantCulture)} num_workers:{workers} random_seed:{seed}"};
        FjspSchedule Read(Func<IntVar,long> val)=>new(
            Enumerable.Range(0,f.Jobs).Select(j=>Enumerable.Range(0,f.Ops[j].Length).Select(k=>Array.FindIndex(pres[j][k],p=>val(p)==1)).ToArray()).ToArray(),
            Enumerable.Range(0,f.Jobs).Select(j=>st[j].Select(v=>val(v)).ToArray()).ToArray());
        var status=onSolution is null?solver.Solve(md):solver.Solve(md,new Incumbents(cb=>onSolution(Read(v=>cb.Value(v)),cb.Value(obj))));
        if(status is not (CpSolverStatus.Optimal or CpSolverStatus.Feasible))return new(status.ToString(),null,null,null,sw.Elapsed.TotalSeconds);
        return new(status.ToString(),Read(v=>solver.Value(v)),solver.Value(obj),(long)Math.Ceiling(solver.BestObjectiveBound-1e-9),sw.Elapsed.TotalSeconds);
    }

    /// <summary>Two-objective Pareto front by the epsilon-constraint method: minimise A (tie-break B) subject to B &lt;= eps,
    /// then tighten eps to B-1 of the point found, until infeasible or the point budget is used. Each point is a verified
    /// schedule; a point is reported as proven non-dominated only if both solves were optimal. The front is information
    /// for management, who choose; the engine does not.</summary>
    public static List<(long A,long B,FjspSchedule S,bool Proven)> Pareto(Fjsp f,string a,string b,int maxPoints,double secondsPerPoint)
    {
        (long,long,long) Wt(string o,long big)=>o switch{"makespan"=>(big,0,0),"weighted-tardiness"=>(0,big,0),"cost"=>(0,0,big),_=>throw new ArgumentException(o)};
        long Pick(string o,FjspVerifier.Verdict v)=>o switch{"makespan"=>v.Makespan,"weighted-tardiness"=>v.WeightedTardiness,_=>v.Cost};
        var front=new List<(long,long,FjspSchedule,bool)>();long? eps=null;
        // lexicographic weights: A dominates (scaled above any possible B), B breaks ties
        long scaleB=1+(b=="cost"?f.Ops.Sum(o=>o.Sum(op=>(long)op.Max(x=>x.Cost))):f.Ops.Sum(o=>o.Sum(op=>(long)op.Max(x=>x.Duration)))*Math.Max(1,f.Jobs)*Math.Max(1,f.Weight.DefaultIfEmpty(1).Max())+(f.Release.Length==0?0:f.Release.Max())*f.Jobs);
        for(int i=0;i<maxPoints;i++)
        {
            var wa=Wt(a,scaleB);var wb=Wt(b,1);var w=(wa.Item1+wb.Item1,wa.Item2+wb.Item2,wa.Item3+wb.Item3);
            var g=f.With(w,b=="makespan"?eps:null,b=="weighted-tardiness"?eps:null,b=="cost"?eps:null);
            var r=CpSat(g,secondsPerPoint,1);
            if(r.Schedule is null)break;
            var v=FjspVerifier.Check(g,r.Schedule);if(!v.Valid)break;
            long va=Pick(a,v),vb=Pick(b,v);
            if(front.Count==0||vb<front[^1].Item2)front.Add((va,vb,r.Schedule,r.Status=="Optimal"));
            eps=vb-1;if(eps<0)break;
        }
        return front;
    }

    /// <summary>Machine failure at time t on machine m for d time units: operations started before t stay exactly as they
    /// are (the past and work in progress cannot change; an operation running on m at t is assumed lost and redone after
    /// repair is NOT modelled — it is kept, i.e. the failure starts after it finishes); everything else is re-optimised
    /// from t with the new downtime. Returns the repaired instance and the frozen operations.</summary>
    public static (Fjsp Instance,Dictionary<(int J,int K),(int Choice,long Start)> Frozen) Disrupt(Fjsp f,FjspSchedule s,int machine,int t,int duration)
    {
        var frozen=new Dictionary<(int,int),(int,long)>();int failStart=t;
        for(int j=0;j<f.Jobs;j++)for(int k=0;k<f.Ops[j].Length;k++)if(s.Start[j][k]<t)
        {
            frozen[(j,k)]=(s.Choice[j][k],s.Start[j][k]);
            var a=f.Ops[j][k][s.Choice[j][k]];if(a.Machine==machine)failStart=(int)Math.Max(failStart,s.Start[j][k]+a.Duration);
        }
        var g=new Fjsp{Name=f.Name+"-disrupted",Machines=f.Machines,Ops=f.Ops,Release=f.Release,Due=f.Due,Weight=f.Weight,Family=f.Family,Setup=f.Setup,
            Downtime=[..f.Downtime,(machine,failStart,failStart+duration)],OperatorCapacity=f.OperatorCapacity,WeightedTardiness=f.WeightedTardiness};
        return (g,frozen);
    }
}
