using System.Text.Json;
using ScaleBench;
using WowDi.Research.Sparse;

namespace WowDi.Research.Engine.General;

/// <summary>Outcome of the general engine. Verdicts: Rejected (data/model validation failed — nothing solved),
/// Infeasible (solver proof, not certified exactly), Verified (exact check of every rule passed), Abstained
/// (no exactly verified plan within the budget), Optimal (verified and the solver's dual bound closes the gap).</summary>
public sealed record GeneralResult(string Verdict,IReadOnlyList<CompileError> Errors,string? ObjectiveExact,double? Bound,double? GapPercent,
    IReadOnlyDictionary<string,string>? Values,IReadOnlyList<string> Violations,IReadOnlyList<string> Notes,string Structure,int Columns,int Rows);

public static class GeneralEngine
{
    /// <summary>Three validation layers: (1) data — complete, typed, with provenance, units consistent; (2) model — every rule
    /// linear and dimensionally consistent, constant rules true on the data; (3) solution — an independent exact check of
    /// every compiled row in rational arithmetic, plus a check against the spec's own source text (Evaluate).</summary>
    public static GeneralResult Solve(ModelSpec spec,double seconds=10,bool allowAssumptions=false)
    {
        if(spec.Combine=="lexicographic"&&spec.Objectives.Count>1)return SolveLexicographic(spec,seconds,allowAssumptions);
        return SolveStage(spec,seconds,allowAssumptions,null,null);
    }

    /// <summary>Lexicographic goals: optimise by priority; each later stage holds the earlier goals at their verified
    /// optimum. A stage that is not proven optimal stops the sequence (later goals would rest on an unproven value).</summary>
    static GeneralResult SolveLexicographic(ModelSpec spec,double seconds,bool allowAssumptions)
    {
        var order=spec.Objectives.OrderBy(g=>g.Priority).ToList();var held=new List<(string,Q)>();GeneralResult? last=null;var notes=new List<string>();
        foreach(var g in order)
        {
            var r=SolveStage(spec,seconds/order.Count,allowAssumptions,g.Id,held);
            if(r.Verdict!="Optimal")
                return r with{Verdict=r.Verdict=="Verified"?"Verified":r.Verdict,Notes=[..notes,..r.Notes,$"goal {g.Id}: {r.Verdict}; later goals not optimised"]};
            var v=Q.Parse(r.ObjectiveExact!.Split(' ')[0]);held.Add((g.Id,v));notes.Add($"goal {g.Id} (priority {g.Priority}) = {r.ObjectiveExact}");last=r;
        }
        return last! with{Notes=[..notes,..last.Notes],ObjectiveExact=string.Join("; ",notes)};
    }

    static GeneralResult SolveStage(ModelSpec spec,double seconds,bool allowAssumptions,string? goal,IReadOnlyList<(string,Q)>? held)
    {
        var (cm,errs)=GeneralCompiler.Compile(spec,allowAssumptions,goal,held);
        if(cm is null)return new("Rejected",errs,null,null,null,null,[],[],"-",0,0);
        var m=cm.Model;var notes=new List<string>(cm.Notes);
        var structure=Classify(cm);notes.Add("structure: "+structure);
        // adaptive route: with a decomposable structure, the plain MIP gets half the budget; if it is not proven optimal,
        // the generic Lagrangian decomposition gets the rest and the better EXACTLY verified plan is kept
        var structureFound=m.Columns>=200?GeneralDecomposition.Detect(cm):null;
        var run=HighsBridge.Solve(m,false,structureFound is null?seconds:seconds/2,1);
        GeneralDecomposition.Outcome? dec=null;
        if(structureFound is not null&&run.Status!="kOptimal")
        {
            dec=GeneralDecomposition.Solve(cm,seconds/2);
            if(dec?.Plan is {} dp)
            {
                var dc=SparseVerifier.Check(m,dp);
                var rc0=run.X is {} rx?SparseVerifier.Check(m,rx.Select((v,j)=>m.Integer[j]?Q.Of((long)Math.Round(v)):Q.FromDouble(v)).ToArray()):null;
                if(dc.ExactFeasible&&(rc0 is null||!rc0.ExactFeasible||dc.Objective<rc0.Objective))
                    run=run with{X=dp.Select(q=>q.ToDouble()).ToArray(),Status="decomposition"};
            }
            if(dec?.Bound is {} lb&&(run.DualBound is null||lb>run.DualBound))run=run with{DualBound=lb};
            notes.Add("route: "+(dec?.Note??"decomposition found no plan")+$"; plain MIP status {run.Status}");
        }
        if(run.Status is "kInfeasible")return new("Infeasible",[],null,null,null,null,[],[..notes,"solver reports infeasible (not an exact certificate)"],structure,m.Columns,m.Rows);
        if(run.X is not {} xd)return new("Abstained",[],null,null,null,null,[],[..notes,"no plan within the budget: "+run.Status],structure,m.Columns,m.Rows);
        // integer columns are rounded (solver tolerance), continuous columns are taken as exact dyadic values
        var xq=new Q[m.Columns];for(int j=0;j<m.Columns;j++)xq[j]=m.Integer[j]?Q.Of(new System.Numerics.BigInteger(Math.Round(xd[j])),System.Numerics.BigInteger.One):Q.FromDouble(xd[j]);
        RepairSoftSlacks(cm,xq);
        var chk=SparseVerifier.Check(m,xq);
        var viol=new List<string>();
        // continuous columns: the float point is usually a slightly perturbed rational vertex. Try continued-fraction snaps with
        // growing denominators and keep the exactly feasible candidate with the best exact objective (raw point included).
        if(m.Integer.Any(b=>!b))
            foreach(var den in new long[]{1,10,100,1000,10_000,1_000_000})
            {
                var cand=(Q[])xq.Clone();for(int j=0;j<m.Columns;j++)if(!m.Integer[j])cand[j]=Snap(Q.FromDouble(xd[j]),den);
                RepairSoftSlacks(cm,cand);var c2=SparseVerifier.Check(m,cand);
                if(c2.ExactFeasible&&(!chk.ExactFeasible||c2.Objective<chk.Objective)){xq=cand;chk=c2;}
            }
        var own=Evaluate(cm,xq);   // second, independent check against the spec text
        viol.AddRange(own);
        if(!chk.ExactFeasible||own.Count>0)
        {
            if(!chk.ExactFeasible)viol.Add($"compiled model: {chk.ViolatedRows} rows, {chk.ViolatedColumns} columns violated (max {chk.MaxRowViolation})");
            return new("Abstained",[],null,null,null,null,viol,[..notes,"the plan is not exactly feasible: no decision is offered"],structure,m.Columns,m.Rows);
        }
        var obj=cm.Negated?-chk.Objective:chk.Objective;
        double? bound=run.DualBound is {} db?(cm.Negated?-db:db):null;
        double? gap=null;
        if(run.DualBound is {} d){var o=chk.Objective.ToDouble();gap=Math.Abs(o-d)/Math.Max(1e-9,Math.Abs(o))*100;}
        var verdict=run.Status=="kOptimal"&&gap is <=1e-4?"Optimal":"Verified";
        if(m.Integer.All(b=>!b))
        {   // pure LP: optimality is PROVEN exactly (weak duality with the solver's duals, exact rational arithmetic), not claimed
            var lp=HighsBridge.Solve(m,true,seconds,1);
            var cert=lp.RowDual is {} y?WowDi.Research.Certificates.SafeBound.Cleaned(m,y):null;
            if(cert?.Bound is {} lb)
            {
                var exactGap=chk.Objective-lb;bound=(cm.Negated?-lb:lb).ToDouble();gap=exactGap.ToDouble()/Math.Max(1e-9,Math.Abs(chk.Objective.ToDouble()))*100;
                verdict=exactGap==Q.Zero?"Optimal":"Verified";notes.Add(exactGap==Q.Zero?"LP optimality proven by an exact dual certificate":$"exact gap {exactGap}");
            }
            else{verdict="Verified";notes.Add("no exact dual certificate: feasibility verified, optimality not proven");}
        }
        else if(verdict=="Optimal")notes.Add("optimality reported by the MIP solver within 1e-4 %; feasibility and objective verified exactly");
        var values=new Dictionary<string,string>(StringComparer.Ordinal);
        for(int j=0;j<m.Columns;j++)if(xq[j]!=Q.Zero)values[$"{cm.Cols[j].Var}[{string.Join(",",cm.Cols[j].Index)}]"]=xq[j].ToString();
        return new(verdict,[],obj.ToString()+" "+cm.ObjectiveUnit,bound,gap,values,[],notes,structure,m.Columns,m.Rows);
    }

    /// <summary>Best rational approximation with denominator ≤ maxDen (continued fractions); used only to propose candidates,
    /// which are then checked exactly.</summary>
    static Q Snap(Q v,long maxDen)
    {
        if(v.Sign==0)return Q.Zero;
        System.Numerics.BigInteger h0=0,h1=1,k0=1,k1=0,n=v.N,d=v.D;
        while(!d.IsZero)
        {
            var a=System.Numerics.BigInteger.Divide(n,d);if(n.Sign<0&&a*d!=n)a-=1;
            var h2=a*h1+h0;var k2=a*k1+k0;if(k2>maxDen)break;
            h0=h1;h1=h2;k0=k1;k1=k2;var r=n-a*d;n=d;d=r;
        }
        return k1.IsZero?Q.Zero:Q.Of(h1,k1);
    }

    /// <summary>A violation column of a soft rule appears in exactly one row with coefficient ±1 and has a positive cost, so
    /// its exact optimal value given the other columns is the exact shortfall max(0, ·). Replaces the solver's float value.</summary>
    static void RepairSoftSlacks(CompiledModel cm,Q[] x)
    {
        var m=cm.Model;
        for(int i=0;i<m.Rows;i++)
        {
            int sc=-1;Q coef=Q.Zero,rest=Q.Zero;
            for(int k=m.RowStart[i];k<m.RowStart[i+1];k++)
            {
                int j=m.ColIndex[k];var a=m.Pool[m.ValueIndex[k]];
                if(cm.Cols[j].SoftOf is not null){sc=j;coef=a;}else rest+=a*x[j];
            }
            if(sc<0)continue;
            Q need=Q.Zero;
            if(m.RowUpper[i]>=0){var h=m.Pool[m.RowUpper[i]];var v=(h-rest)/coef;if(coef<Q.Zero&&v>need)need=v;}   // rest - s <= h  →  s >= rest - h
            if(m.RowLower[i]>=0){var l=m.Pool[m.RowLower[i]];var v=(l-rest)/coef;if(coef>Q.Zero&&v>need)need=v;}   // rest + s >= l  →  s >= l - rest
            x[sc]=need;
        }
    }

    /// <summary>Structure read from the compiled model, not from names: share of integer columns, coupling of rows,
    /// presence of time-linking rows (shifted indices). Used for selection reporting, never to change the model.</summary>
    public static string Classify(CompiledModel cm)
    {
        var m=cm.Model;int ints=m.Integer.Count(b=>b);
        var kind=ints==0?"LP":ints==m.Columns?"pure integer":"mixed integer";
        bool temporal=cm.Spec.Rules.Any(r=>r.Rule.Contains("-1]",StringComparison.Ordinal)||r.Rule.Contains("- 1]",StringComparison.Ordinal));
        int maxRow=0;for(int i=0;i<m.Rows;i++)maxRow=Math.Max(maxRow,m.RowStart[i+1]-m.RowStart[i]);
        return $"{kind}{(temporal?", multi-period":"")}, widest rule {maxRow} terms";
    }

    /// <summary>Second check of the plan: recompiles the spec (determinism), maps columns by their trace (variable + index)
    /// and evaluates every rule row in exact rationals, reporting violations by rule id and binding. This shares the compiler,
    /// so it is NOT the independent reference: independence comes from the hand-written reference models in the tests.</summary>
    public static List<string> Evaluate(CompiledModel cm,Q[] x)
    {
        var res=new List<string>();
        var (again,_)=GeneralCompiler.Compile(cm.Spec,true,cm.ActiveGoal,cm.GoalLimits);
        if(again is null){res.Add("spec no longer compiles");return res;}
        if(again.Model.Columns!=cm.Model.Columns||again.Model.Rows!=cm.Model.Rows){res.Add("compilation is not deterministic");return res;}
        // map by trace (variable + index), so a re-ordering would still be compared correctly
        var map=new Q[again.Model.Columns];
        for(int j=0;j<again.Cols.Count;j++)
        {
            var c=again.Cols[j];
            var k=cm.Cols.FindIndex(o=>o.Var==c.Var&&o.Index.SequenceEqual(c.Index));
            if(k<0){res.Add($"column {c.Var} missing");return res;}
            map[j]=x[k];
        }
        var chk=SparseVerifier.Check(again.Model,map);
        for(int i=0;i<again.Model.Rows&&res.Count<20;i++)
        {
            var q=Q.Zero;for(int k=again.Model.RowStart[i];k<again.Model.RowStart[i+1];k++)q+=again.Model.Pool[again.Model.ValueIndex[k]]*map[again.Model.ColIndex[k]];
            var lo=again.Model.RowLower[i]>=0?again.Model.Pool[again.Model.RowLower[i]]:(Q?)null;var hi=again.Model.RowUpper[i]>=0?again.Model.Pool[again.Model.RowUpper[i]]:(Q?)null;
            if(lo is {} l&&q<l||hi is {} h&&q>h)res.Add($"rule {again.Rows[i].RuleId} [{again.Rows[i].Binding}] violated: {q} not within [{lo?.ToString()??"-inf"},{hi?.ToString()??"+inf"}]");
        }
        if(!chk.ExactFeasible&&res.Count==0)res.Add("column bounds/integrality violated");
        return res;
    }

    public sealed record TradeOffPoint(Q Secondary,Q Primary,string Verdict);
    /// <summary>Trade-off curve (epsilon constraint) between two management goals: the secondary goal is held at a series of
    /// levels between its own optimum and its value at the primary optimum, and the primary goal is optimised at each level.
    /// Only exactly verified, solver-optimal points are reported; the curve never invents a preference between goals.</summary>
    public static List<TradeOffPoint> TradeOff(ModelSpec spec,string primary,string secondary,int levels=5,double seconds=5)
    {
        var lex=spec with{Combine="lexicographic",Objectives=spec.Objectives.Select(g=>g with{Weight=null,Priority=g.Id==primary?1:g.Id==secondary?2:3+spec.Objectives.ToList().IndexOf(g)}).ToList()};
        Q? Value(GeneralResult r)=>r.Verdict=="Optimal"?Q.Parse(r.ObjectiveExact!.Split(' ')[0]):null;
        var best2=Value(SolveStage(lex,seconds,false,secondary,null));                                  // secondary alone
        var p1=SolveStage(lex,seconds,false,primary,null);var v1=Value(p1);if(best2 is null||v1 is null)return [];
        var at1=Value(SolveStage(lex,seconds,false,secondary,[(primary,v1.Value)]));                    // secondary given primary optimum
        if(at1 is null)return [];
        var pts=new List<TradeOffPoint>();
        for(int k=0;k<levels;k++)
        {
            var eps=levels==1?at1.Value:best2.Value+(at1.Value-best2.Value)*Q.Of(k,levels-1);
            var r=SolveStage(lex,seconds,false,primary,[(secondary,eps)]);
            if(Value(r) is {} v)pts.Add(new(eps,v,r.Verdict));
        }
        return pts;
    }

    public static ModelSpec Parse(string json)=>JsonSerializer.Deserialize<ModelSpec>(json,Json.Options)??throw new JsonException("empty spec");
}
