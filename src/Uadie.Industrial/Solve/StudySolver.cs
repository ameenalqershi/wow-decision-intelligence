using System.Diagnostics;
using Highs;
using IndustrialGeneralMath;
using WowDi.Research.Sparse;

namespace WowDi.IndustrialPlanning;

public sealed record StudyRun(string Status, string Method, StudyVerdict? Result, StudyEvidence? Evidence, string[] Missing,StudyReduction? Reduction=null);

public static partial class StudySolver
{
    public static StudyRun Solve(IndustrialStudy study, string goal = "min-cost", int seconds = 30, CancellationToken token = default, bool enableBranchProof = true)
        =>SolveCore(study,goal,seconds,token,enableBranchProof,true);

    // Explicit ablation overload; keep the existing public signature intact.
    public static StudyRun Solve(IndustrialStudy study,bool enableAffineReduction,string goal="min-cost",int seconds=30,CancellationToken token=default,bool enableBranchProof=true)
        =>SolveCore(study,goal,seconds,token,enableBranchProof,enableAffineReduction);

    private static StudyRun SolveCore(IndustrialStudy study,string goal,int seconds,CancellationToken token,bool enableBranchProof,bool enableAffineReduction)
    {
        token.ThrowIfCancellationRequested();
        string? metricId=goal.StartsWith("min-metric:",StringComparison.Ordinal)?goal["min-metric:".Length..]:null;
        Admission.Require((goal is "min-cost" or "min-net-cost" or "min-fefo" or "feasibility"||metricId is not null&&study.Data.Planning?.Metrics?.Any(m=>m.Id==metricId)==true) && seconds is >= 1 and <= 3600, "Invalid goal or native solve time limit.");
        bool fefo=goal=="min-fefo";
        if(fefo) Admission.Require(study.Data.TraceLots==true && (study.Data.FefoScoring is not null || study.Data.Orders.Select(o=>o.Unit).Distinct(StringComparer.Ordinal).Count()==1) && study.Data.Orders.All(o=>(o.EligibleLots is not null || o.Lot is not null) && (o.MinimumDelivery??o.Quantity)==o.Quantity && (o.ShortfallPenalty is null || o.MinimumDelivery==o.Quantity)),"FEFO requires explicit eligible or fixed lots, full delivery and common units or declared scoring.");
        bool netCost=goal=="min-net-cost";
        bool minimize = goal == "min-cost"||netCost||metricId is not null||fefo;
        var missing = minimize ? study.Readiness.MissingForCost : study.Readiness.MissingForPlanning;
        if(netCost)missing=[..missing,..study.Data.Orders.Where(o=>o.RevenuePerUnit is null).Select(o=>"orders["+o.Id+"].revenuePerUnit")];
        if (missing.Length != 0) return new("NeedsData","admission",null,null,missing);
        if(goal=="min-cost"&&study.Data.Planning?.LinkedCapacityProof==true)
        {
            using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
            using var linked=CancellationTokenSource.CreateLinkedTokenSource(token,deadline.Token);
            try{return LinkedCapacitySolver.Solve(study,linked.Token);}
            catch(OperationCanceledException)when(!token.IsCancellationRequested){return new("Unknown","exact-linked-capacity-dp",null,null,[]);}
        }
        var m = StudyCompiler.Compile(study.Data,minimize,token,netCost,metricId,fefo);
        if(!fefo&&minimize&&FiniteIntegerStudy.Admit(study.Data)){using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(seconds));using var linked=CancellationTokenSource.CreateLinkedTokenSource(token,deadline.Token);try{return FiniteIntegerSolver.Solve(study,m,goal,linked.Token);}catch(OperationCanceledException)when(!token.IsCancellationRequested){return new("Unknown","finite-integer-enumeration",null,null,[]);}}
        if(goal=="min-cost"&&LinkedCapacityProfile.Discover(study.Data) is {} discovered)
        {
            using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
            using var linked=CancellationTokenSource.CreateLinkedTokenSource(token,deadline.Token);
            try{return LinkedCapacitySolver.SolveCore(study,discovered,null,null,0,null,linked.Token).Run;}
            catch(OperationCanceledException)when(!token.IsCancellationRequested){return new("Unknown","exact-linked-capacity-dp",null,null,[]);}
        }
        if(!fefo&&minimize&&enableBranchProof)
        {
            var componentTimer=Stopwatch.StartNew();
            if(TryComponents(study,goal,seconds,token,enableAffineReduction) is {} composed)
            {
                if(composed.Status!="Unknown")return composed;
                int remaining=(int)Math.Floor(seconds-componentTimer.Elapsed.TotalSeconds);
                if(remaining<1)return composed;
                seconds=remaining;
            }
        }
        var reduction=FixedColumnReduction.Apply(m,token);
        m=reduction.Model;
        SingletonElimination? singleton=null;
        EqualityRankReduction? rank=null;
        AffineColumnReduction? affine=null;
        var direct = m.Variables.Length==0?null:IndependentOffers(m,token);
        if (direct is not null) return Checked(direct.Value.X,direct.Value.Y,"independent-offers");
        singleton=SingletonElimination.Apply(reduction,token);
        if(singleton is not null){reduction=singleton.Reduction;m=reduction.Model;}
        if(m.Variables.Length==0)
        {
            var ray=new Q[m.Rows.Length];
            for(int i=0;i<m.Rows.Length;i++)
            {
                token.ThrowIfCancellationRequested();
                var row=m.Rows[i];
                if(row.Lower is {} lo&&lo>0){ray[i]=1;return Checked(null,ray,singleton is null?"fixed-columns":"singleton-equality");}
                if(row.Upper is {} hi&&hi<0){ray[i]=-1;return Checked(null,ray,singleton is null?"fixed-columns":"singleton-equality");}
            }
            return Checked([],ray,singleton is null?"fixed-columns":"singleton-equality");
        }
        direct = singleton is null?null:IndependentOffers(m,token);
        if (direct is not null) return Checked(direct.Value.X,direct.Value.Y,"singleton-equality");
        var analysis=EqualityRankReduction.Analyze(m,token);
        if(analysis?.Contradiction is {} contradiction)return Checked(null,contradiction,"equality-rank-contradiction");
        if(analysis is not null)
        {
            rank=analysis;
            var old=reduction.Statistics??new StudyReduction(m.Variables.Length,m.Variables.Length,m.Rows.Sum(r=>(long)r.Terms.Length),m.Rows.Sum(r=>(long)r.Terms.Length));
            m=rank.Model;
            reduction=reduction with{Model=m,Statistics=old with{ReducedNonzeros=m.Rows.Sum(r=>(long)r.Terms.Length),EqualityRank=rank.Rank,RedundantEqualityRows=rank.Redundant.Length}};
        }
        if(enableAffineReduction&&AffineColumnReduction.Apply(m,token) is {} transformed)
        {
            affine=transformed;
            var old=reduction.Statistics??new StudyReduction(m.Variables.Length,m.Variables.Length,m.Rows.Sum(r=>(long)r.Terms.Length),m.Rows.Sum(r=>(long)r.Terms.Length));
            m=affine.Model;
            reduction=reduction with{Model=m,Statistics=old with{ReducedVariables=m.Variables.Length,ReducedNonzeros=m.Rows.Sum(r=>(long)r.Terms.Length),AffinePivots=affine.Count,AffineOriginalBits=affine.OriginalBits,AffineReducedBits=affine.ReducedBits}};
        }
        var timer = Stopwatch.StartNew();
        double Remaining() => Math.Max(0,seconds - timer.Elapsed.TotalSeconds);
        StudyRun Unknown() => new("Unknown","sparse-lp-mip",null,null,[],reduction.Statistics);
        StudyRun Checked(Q[]? x, Q[] y, string method)
        {
            var decisions = new Dictionary<string,Q>(StringComparer.Ordinal);
            var prices = new Dictionary<string,Q>(StringComparer.Ordinal);
            if (x is not null)
            {
                foreach(var (id,value) in reduction.Fixed)decisions.Add(id,value);
                var variables=affine?.OriginalVariables??m.Variables;
                if(affine is not null)x=affine.Recover(x);
                for (int j = 0; j < x.Length; j++) if (x[j] != 0) decisions.Add(variables[j].Name,x[j]);
            }
            y=Lift(y,x is null);
            for (int i = 0; i < y.Length; i++) if (y[i] != 0) prices.Add(m.Rows[i].Name,y[i]);
            var evidence = StudyVerifier.Evidence(study,goal,x is null ? "infeasibility" : "plan",decisions,prices);
            var result = StudyVerifier.Verify(study,evidence,token);
            return new(result.Status,method,result,evidence,[],reduction.Statistics);
        }
        Q[] Lift(Q[] y,bool exclusion)
        {
            if(affine is not null)y=affine.Lift(y,exclusion);
            if(rank is not null)y=rank.Lift(y);
            if(singleton is not null)y=singleton.Lift(y,exclusion);
            return y;
        }
        StudyRun? Branch(StudyRun? run)
        {
            if(fefo)return null;
            var proved=TryBranchProof(study,m,run,goal,Remaining(),token,singleton is null&&rank is null&&affine is null?null:Lift);
            return proved is null?null:proved with{Reduction=reduction.Statistics};
        }
        StudyRun Upgrade(StudyRun run) => enableBranchProof&&minimize&&run.Status=="CertifiedGap"&&IndustrialBranchVerifier.Admit(study.Data)&&Remaining()>.05
            ?Branch(run)??run:run;
        using var lp = Open(m,false,Remaining(),token);
        if (lp.GetModelStatus() == HighsModelStatus.kInfeasible)
        {
            if (Remaining() <= 0) return Unknown();
            var elastic = Elastic(m,token);
            using var phase = Open(elastic,false,Remaining(),token);
            if (phase.GetModelStatus() == HighsModelStatus.kOptimal)
            {
                foreach (var pair in Proposals(elastic,phase,token))
                    if (ExactLinear.Infeasible(m,pair.Y).Status == Verdict.ProvenInfeasible)
                        return Checked(null,pair.Y,"phase-one-dual");
            }
            return Unknown();
        }

        var dual = new Q[m.Rows.Length];
        StudyRun? incumbent = null;
        foreach (var pair in Proposals(m,lp,token))
        {
            dual = pair.Y;
            if (ExactLinear.Check(m,pair.X,null).Status != Verdict.VerifiedFeasible) continue;
            var run = Checked(pair.X,dual,"sparse-lp");
            if (!minimize || run.Status == "ProvenOptimal") return run;
            incumbent = run;
        }
        if (!m.Variables.Any(v => v.Integer) || Remaining() <= 0) return incumbent ?? Unknown();
        using var mip = Open(m,true,Remaining(),token);
        var proposal = mip.getSolution().colvalue;
        if (proposal is null || proposal.Length != m.Variables.Length || proposal.Any(v => !double.IsFinite(v))) return incumbent ?? (enableBranchProof&&minimize&&mip.GetModelStatus()==HighsModelStatus.kInfeasible&&IndustrialBranchVerifier.Admit(study.Data)?Branch(null):null) ?? Unknown();
        if(mip.GetModelStatus()==HighsModelStatus.kInfeasible&&incumbent is null&&enableBranchProof&&minimize&&IndustrialBranchVerifier.Admit(study.Data))return Branch(null)??Unknown();
        var candidate = proposal.Select(Approximate).ToArray();
        for (int j = 0; j < candidate.Length; j++)
            if (m.Variables[j].Integer) candidate[j] = Q.FromDouble(Math.Round(proposal[j]));
        if (ExactLinear.Check(m,candidate,null).Status == Verdict.VerifiedFeasible) return Upgrade(Best(Checked(candidate,dual,"sparse-mip"),incumbent));
        if (Remaining() <= 0) return incumbent ?? Unknown();
        for (int j = 0; j < candidate.Length; j++)
            if (m.Variables[j].Integer && (candidate[j] < m.Variables[j].Lower!.Value || candidate[j] > m.Variables[j].Upper!.Value)) return incumbent ?? Unknown();
        var fixedModel = m with { Variables = m.Variables.Select((v,j) => v.Integer ? v with { Lower=candidate[j], Upper=candidate[j] } : v).ToArray() };
        using var repair = Open(fixedModel,false,Remaining(),token);
        foreach (var pair in Proposals(fixedModel,repair,token))
            if (ExactLinear.Check(m,pair.X,null).Status == Verdict.VerifiedFeasible) return Upgrade(Best(Checked(pair.X,dual,"fixed-integer-repair"),incumbent));
        return incumbent ?? Unknown();
    }

    private static StudyRun Best(StudyRun next, StudyRun? previous) =>
        previous?.Result?.Objective is Q old && next.Result?.Objective is Q current && old < current ? previous : next;

    // A row with disjoint positive columns is a bounded continuous knapsack equality.
    // An integral column can use this proposal only when its actual chosen quantity is integral.
    private static (Q[]? X,Q[] Y)? IndependentOffers(LinearModel m, CancellationToken token)
    {
        var used = new bool[m.Variables.Length];
        var x = m.Variables.Select(v => v.Lower!.Value).ToArray();
        var y = new Q[m.Rows.Length];
        for (int i = 0; i < m.Rows.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var r = m.Rows[i];
            if (r.Lower is null || r.Lower != r.Upper) return null;
            Q minimum = 0, maximum = 0;
            foreach (var (j,a) in r.Terms)
            {
                if (a <= 0 || used[j]) return null;
                used[j] = true; minimum += a * x[j]; maximum += a * m.Variables[j].Upper!.Value;
            }
            if (r.Lower < minimum || r.Lower > maximum)
            {
                var ray = new Q[m.Rows.Length];
                ray[i] = r.Lower > maximum ? 1 : -1;
                return (null,ray);
            }
            Q rest = r.Lower.Value - minimum;
            foreach (var (j,a) in r.Terms.OrderBy(t => m.Variables[t.Column].Cost / t.Value))
            {
                if (rest == 0) break;
                Q take = Q.Min(m.Variables[j].Upper!.Value - x[j],rest / a);
                if (take == 0) continue;
                x[j] += take; rest -= take * a; y[i] = m.Variables[j].Cost / a;
                if (m.Variables[j].Integer && !x[j].IsInteger) return null;
            }
        }
        return (x,y);
    }

    private static LinearModel Elastic(LinearModel m, CancellationToken token)
    {
        var vars = m.Variables.Select(v => v with { Cost = 0, Integer = false }).ToList();
        var rows = new LinearRow[m.Rows.Length];
        for (int i = 0; i < rows.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var r = m.Rows[i]; var terms = r.Terms.ToList();
            void Slack(Q sign)
            {
                terms.Add((vars.Count,sign));
                vars.Add(new("phase|" + vars.Count,0,null,false,1));
            }
            if (r.Lower is not null) Slack(1);
            if (r.Upper is not null) Slack(-1);
            rows[i] = r with { Terms = terms.ToArray() };
        }
        return m with { Offset=Q.Zero, Variables = vars.ToArray(), Rows = rows };
    }

    private static IEnumerable<(Q[] X,Q[] Y)> Proposals(LinearModel m, HighsLpSolver solver, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var s = solver.getSolution();
        if (s.colvalue?.Length == m.Variables.Length && s.rowdual?.Length == m.Rows.Length &&
            s.colvalue.All(double.IsFinite) && s.rowdual.All(double.IsFinite))
        {
            var prices = s.rowdual.Select((v,i) => m.Rows[i].Lower is null && v > 0 ? Q.Zero : Approximate(v)).ToArray();
            yield return (s.colvalue.Select(Approximate).ToArray(),prices);
        }
        if (solver.GetModelStatus() != HighsModelStatus.kOptimal) yield break;
        (Q[] X,Q[] Y)? exact = null;
        try { exact = BasisRecovery.Recover(m,solver.getBasis()); }
        catch (Exception e) when (e is InvalidOperationException or NotSupportedException or ArithmeticException) { }
        if (exact is not null) yield return exact.Value;
    }

    private static Q Approximate(double value)
    {
        if (value == Math.Round(value)) return Q.FromDouble(value);
        return Q.Parse(value.ToString("G15",System.Globalization.CultureInfo.InvariantCulture));
    }

    private static HighsLpSolver Open(LinearModel m, bool integer, double seconds, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var starts = new int[m.Rows.Length];
        var cols = new List<int>(); var vals = new List<double>();
        double Convert(Q q)
        {
            double value = q.ToDouble();
            if (!double.IsFinite(value) || Math.Abs(value) >= 1e20 || value == 0 && q != 0)
                throw new NotSupportedException("Coefficient outside the native proposal range.");
            return value;
        }
        for (int i = 0; i < m.Rows.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            starts[i] = cols.Count;
            foreach (var (j,v) in m.Rows[i].Terms) { cols.Add(j); vals.Add(Convert(v)); }
        }
        var model = new HighsModel(m.Variables.Select(v => Convert(v.Cost)).ToArray(),
            m.Variables.Select(v => v.Lower is Q lo ? Convert(lo) : -1e30).ToArray(),
            m.Variables.Select(v => v.Upper is Q hi ? Convert(hi) : 1e30).ToArray(),
            m.Rows.Select(r => r.Lower is Q lo ? Convert(lo) : -1e30).ToArray(),
            m.Rows.Select(r => r.Upper is Q hi ? Convert(hi) : 1e30).ToArray(),
            starts,cols.ToArray(),vals.ToArray(),integer ? m.Variables.Select(v => v.Integer ? 1 : 0).ToArray() : null,
            0,HighsMatrixFormat.kRowwise,HighsObjectiveSense.kMinimize);
        var h = new HighsLpSolver();
        try
        {
            h.setBoolOptionValue("output_flag",0); h.setIntOptionValue("threads",1);
            h.setIntOptionValue("random_seed",1); h.setDoubleOptionValue("time_limit",seconds);
            var result = integer ? h.passMip(model) : h.passLp(model);
            if (result == HighsStatus.kError) throw new NotSupportedException("Native solver could not admit these coefficients.");
            h.run(); token.ThrowIfCancellationRequested();
            return h;
        }
        catch { h.Dispose(); throw; }
    }
}
