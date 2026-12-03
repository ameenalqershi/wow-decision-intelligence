using System.Globalization;
using System.Text.Json;
using WowDi.Research.Sparse;

namespace WowDi.Research.Engine.General;

// ------------------------------------------------------------------------------------------------ specification (wowdi.model/1)
/// <summary>A business environment described as data: sets, parameters (with unit and provenance), decision variables,
/// rules (hard or soft constraints) and management objectives. No code, no sector name: the engine reads the structure.</summary>
public sealed record ModelSpec(string Contract,string Name,string? Currency,IReadOnlyDictionary<string,SetSpec> Sets,
    IReadOnlyDictionary<string,ParamSpec> Params,IReadOnlyDictionary<string,VarSpec> Vars,IReadOnlyList<RuleSpec> Rules,
    IReadOnlyList<GoalSpec> Objectives,string? Combine=null,IReadOnlyList<TemplateUse>? Templates=null);
/// <summary>Ordered set: explicit elements, or Count = n for the integer positions 0..n-1 (time buckets).</summary>
public sealed record SetSpec(IReadOnlyList<string>? Elements=null,int? Count=null);
public sealed record Provenance(string Source,string Version,string Kind);
/// <summary>Values: nested JSON arrays in the order of Over (a scalar when Over is empty), or an object mapping
/// "e1|e2" keys to numbers; numbers are exact decimals.</summary>
public sealed record ParamSpec(IReadOnlyList<string> Over,string Unit,JsonElement Values,Provenance Source);
/// <summary>Over: binders "p in P"; Lower/Upper: constant expressions that may use those index names.</summary>
public sealed record VarSpec(IReadOnlyList<string> Over,string Type,string Unit,string Lower="0",string? Upper=null);
/// <summary>A rule of the environment: forall binders, optional condition, a relation; soft rules carry a penalty per unit
/// of violation (a constant expression whose unit converts the violation into the objective's unit).</summary>
public sealed record RuleSpec(string Id,string Rule,IReadOnlyList<string>? Forall=null,string? Where=null,string? Source=null,bool Soft=false,string? Penalty=null);
/// <summary>Objective: sense minimize|maximize, a linear expression; Weight (constant expression with unit) when several
/// objectives are combined by weights, Priority when combined lexicographically. Never chosen by the engine.</summary>
/// Unit: what the goal is measured in (default: the environment's currency); checked symbolically, so a cost with a wrong
/// unit cannot pass unnoticed.
public sealed record GoalSpec(string Id,string Sense,string Expr,string? Weight=null,int? Priority=null,string? Unit=null);
public sealed record TemplateUse(string Template,IReadOnlyDictionary<string,string> Args);

public sealed record CompileError(string Where,string Message);
public sealed record ColInfo(string Var,string[] Index,bool Integer,Unit Unit,string? SoftOf=null);
public sealed record RowInfo(string RuleId,string Binding,string Kind,string? Source);

/// <summary>Result of compiling a spec: the exact sparse model (always minimisation: a maximised objective is negated),
/// full traceability of rows and columns, and the bound syntax trees for the independent evaluator.</summary>
public sealed class CompiledModel
{
    public required SparseModel Model{get;init;}
    public required List<ColInfo> Cols{get;init;}
    public required List<RowInfo> Rows{get;init;}
    public required bool Negated{get;init;}
    public required string ObjectiveUnit{get;init;}
    public required Dictionary<(string Var,string Key),int> ColIndex{get;init;}
    public required ModelSpec Spec{get;init;}
    public required List<string> Notes{get;init;}
    public string? ActiveGoal{get;init;}
    public IReadOnlyList<(string Goal,Q Value)>? GoalLimits{get;init;}
}

public static class GeneralCompiler
{
    public const string ContractId="wowdi.model/1";
    public static readonly string[] Kinds=["actual","forecast","assumption"];

    sealed class Ctx
    {
        public required ModelSpec S;
        public readonly Dictionary<string,List<string>> Sets=new(StringComparer.Ordinal);
        public readonly Dictionary<string,(ParamSpec Spec,Unit Unit,Dictionary<string,Q> Values)> Params=new(StringComparer.Ordinal);
        public readonly Dictionary<string,(VarSpec Spec,Unit Unit,List<Binder> Over)> Vars=new(StringComparer.Ordinal);
        public readonly List<CompileError> Errors=[];
        public readonly Dictionary<(string,string),int> Col=new();
    }

    /// <summary>Linear form: Σ coef·column + constant, all in one unit.</summary>
    sealed class Lin
    {
        public readonly Dictionary<int,Q> C=new();public Q K=Q.Zero;public Unit U=Unit.One;public bool HasVars=>C.Count>0;
        /// <summary>A unit-free zero (the literal 0 without a unit, or an empty sum): compatible with any unit. Units are
        /// checked symbolically: a parameter whose VALUE happens to be zero is never free, so data cannot hide a unit error.</summary>
        public bool Free;
        public static Lin Const(Q v,Unit u)=>new(){K=v,U=u};
    }

    /// <param name="activeGoal">lexicographic mode: the goal optimised in this stage (default: highest priority)</param>
    /// <param name="goalLimits">lexicographic mode: earlier goals held at their optimum (minimise: expr &lt;= value; maximise: expr &gt;= value)</param>
    public static (CompiledModel? Model,List<CompileError> Errors) Compile(ModelSpec spec,bool allowAssumptions=false,string? activeGoal=null,
        IReadOnlyList<(string Goal,Q Value)>? goalLimits=null)
    {
        var x=new Ctx{S=spec};var e=x.Errors;
        if(spec.Contract!=ContractId)e.Add(new("contract",$"expected {ContractId}"));
        if(spec.Templates is {Count:>0})e.Add(new("templates","templates must be expanded before compilation (use Templates.Expand)"));
        // sets
        foreach(var (n,s) in spec.Sets??new Dictionary<string,SetSpec>())
        {
            if(!IsName(n)){e.Add(new("sets."+n,"invalid set name"));continue;}
            List<string> el=s.Elements is {} es?[..es]:s.Count is >0 and <=100_000 and var c?Enumerable.Range(0,c).Select(i=>i.ToString(CultureInfo.InvariantCulture)).ToList():[];
            if(s.Elements is not null&&s.Count is not null)e.Add(new("sets."+n,"give elements or count, not both"));
            if(el.Count==0)e.Add(new("sets."+n,"empty set (insufficient data)"));
            if(el.Distinct(StringComparer.Ordinal).Count()!=el.Count)e.Add(new("sets."+n,"duplicate elements"));
            if(el.Any(z=>z.Length is 0 or >64||z.Contains('|')))e.Add(new("sets."+n,"elements must be 1..64 characters without '|'"));
            x.Sets[n]=el;
        }
        // parameters: complete data, units, provenance
        foreach(var (n,p) in spec.Params??new Dictionary<string,ParamSpec>())
        {
            var where="params."+n;
            if(!IsName(n)){e.Add(new(where,"invalid name"));continue;}
            if(p.Over is null||p.Over.Any(s=>!x.Sets.ContainsKey(s))){e.Add(new(where,"indexed by an unknown set"));continue;}
            Unit u;try{u=Unit.Parse(p.Unit);}catch(FormatException ex){e.Add(new(where,ex.Message));continue;}
            if(p.Source is null||string.IsNullOrWhiteSpace(p.Source.Source)||string.IsNullOrWhiteSpace(p.Source.Version))e.Add(new(where,"source and version are required"));
            else if(!Kinds.Contains(p.Source.Kind))e.Add(new(where,"kind must be actual, forecast or assumption"));
            else if(p.Source.Kind=="assumption"&&!allowAssumptions)e.Add(new(where,"an assumption is not accepted unless the policy explicitly allows assumptions"));
            var vals=new Dictionary<string,Q>(StringComparer.Ordinal);
            try{ReadValues(p.Values,p.Over.Select(s=>x.Sets[s]).ToList(),0,[],vals,where,e);}
            catch(Exception ex) when(ex is InvalidOperationException or FormatException or JsonException){e.Add(new(where,"malformed values: "+ex.Message));}
            var expected=p.Over.Aggregate(1L,(a,s)=>a*x.Sets[s].Count);
            if(vals.Count!=expected)e.Add(new(where,$"{vals.Count} values for {expected} index combinations (missing or extra data; nothing is filled in)"));
            x.Params[n]=(p,u,vals);
        }
        // variables
        foreach(var (n,v) in spec.Vars??new Dictionary<string,VarSpec>())
        {
            var where="vars."+n;
            if(!IsName(n)||x.Params.ContainsKey(n)){e.Add(new(where,"invalid or duplicate name"));continue;}
            if(v.Type is not ("integer" or "continuous" or "binary")){e.Add(new(where,"type must be integer, continuous or binary"));continue;}
            List<Binder> over;try{over=(v.Over??[]).Select(ExprParser.ParseBinder).ToList();}catch(FormatException ex){e.Add(new(where,ex.Message));continue;}
            if(over.Any(b=>!x.Sets.ContainsKey(b.Set))){e.Add(new(where,"indexed by an unknown set"));continue;}
            try{x.Vars[n]=(v,Unit.Parse(v.Unit),over);}catch(FormatException ex){e.Add(new(where,ex.Message));}
        }
        if(e.Count>0)return (null,e);

        var cols=new List<ColInfo>();var lo=new List<Q?>();var hi=new List<Q?>();var ints=new List<bool>();
        foreach(var (n,(v,u,over)) in x.Vars)
        {
            _setOf=over.ToDictionary(b=>b.Var,b=>b.Set,StringComparer.Ordinal);
            foreach(var bind in Bindings(x,over,null))
            {
                var key=string.Join("|",over.Select(b=>bind[b.Var]));
                Q? l=null,h=null;
                try
                {
                    if(v.Type=="binary"){l=Q.Zero;h=Q.One;}
                    else
                    {
                        if(!string.IsNullOrWhiteSpace(v.Lower)){var f=Eval(x,ExprParser.ParseExpr(v.Lower),bind,$"vars.{n}.lower");if(f.HasVars)throw new FormatException("bounds must be constant");CheckUnit(f,u,$"vars.{n}.lower",x.Errors);l=f.K;}
                        if(v.Upper is not null){var f=Eval(x,ExprParser.ParseExpr(v.Upper),bind,$"vars.{n}.upper");if(f.HasVars)throw new FormatException("bounds must be constant");CheckUnit(f,u,$"vars.{n}.upper",x.Errors);h=f.K;}
                        if(l is {} lv&&h is {} hv&&lv>hv)e.Add(new($"vars.{n}[{key}]",$"lower bound {lv} above upper bound {hv}"));
                    }
                }
                catch(FormatException ex){e.Add(new($"vars.{n}",ex.Message));}
                x.Col[(n,key)]=cols.Count;cols.Add(new(n,key.Split('|'),v.Type!="continuous",u));lo.Add(l);hi.Add(h);ints.Add(v.Type!="continuous");
                if(cols.Count>2_000_000){e.Add(new("vars","more than 2,000,000 columns"));return (null,e);}
            }
        }
        _setOf=new(StringComparer.Ordinal);
        if(e.Count>0)return (null,e);

        // objectives (management's choice: single, weighted, or lexicographic)
        var goals=spec.Objectives??[];
        if(goals.Count==0)e.Add(new("objectives","at least one objective is required (the engine does not choose goals)"));
        var combine=spec.Combine??(goals.Count==1?"single":null);
        if(goals.Count>1&&combine is not ("weighted" or "lexicographic"))e.Add(new("objectives","several objectives: state combine = weighted (with weights) or lexicographic (with priorities)"));
        if(combine=="weighted"&&goals.Any(g=>g.Weight is null))e.Add(new("objectives","weighted: every objective needs a management weight"));
        if(combine=="lexicographic"&&(goals.Any(g=>g.Priority is null)||goals.Select(g=>g.Priority).Distinct().Count()!=goals.Count))e.Add(new("objectives","lexicographic: unique priorities are required"));
        if(e.Count>0)return (null,e);

        var rows=new List<(int[] C,Q[] V,Q? L,Q? H)>();var info=new List<RowInfo>();
        var objLin=new Lin();Unit? objUnit=null;bool negate=false;
        if(combine=="lexicographic"&&(spec.Rules??[]).Any(r=>r.Soft))
            return (null,[new("objectives","lexicographic goals with soft rules: the penalty would have no single unit; make the rules hard or use weights")]);
        var primary=combine=="lexicographic"?(activeGoal is null?goals.OrderBy(g=>g.Priority).First():goals.FirstOrDefault(g=>g.Id==activeGoal)):goals[0];
        if(primary is null)return (null,[new("objectives",$"unknown goal '{activeGoal}'")]);
        foreach(var (gid,val) in goalLimits??[])
        {
            var g=goals.FirstOrDefault(z=>z.Id==gid);if(g is null)return (null,[new("objectives",$"unknown goal '{gid}'")]);
            try
            {
                var f=Eval(x,ExprParser.ParseExpr(g.Expr),new(StringComparer.Ordinal),"objectives."+gid);
                var keys=f.C.Keys.ToArray();var rhs=val-f.K;
                rows.Add((keys,keys.Select(k=>f.C[k]).ToArray(),g.Sense=="maximize"?rhs:null,g.Sense=="minimize"?rhs:null));
                info.Add(new("goal."+gid,"held at "+val,"goal",null));
            }
            catch(FormatException ex){e.Add(new("objectives."+gid,ex.Message));}
        }
        negate=primary.Sense=="maximize";
        foreach(var g in combine=="lexicographic"?[primary]:goals)
        {
            if(g.Sense is not ("minimize" or "maximize")){e.Add(new("objectives."+g.Id,"sense must be minimize or maximize"));continue;}
            try
            {
                var f=Eval(x,ExprParser.ParseExpr(g.Expr),new(StringComparer.Ordinal),"objectives."+g.Id);
                if((g.Unit??spec.Currency) is {} declared&&!f.Free&&!f.U.Equals(Unit.Parse(declared)))
                    throw new FormatException($"objective is measured in {f.U}, declared {declared} (state the goal's unit if it is not money)");
                if(combine=="weighted")
                {
                    var w=Eval(x,ExprParser.ParseExpr(g.Weight!),new(StringComparer.Ordinal),"objectives."+g.Id+".weight");
                    if(w.HasVars||w.K<=Q.Zero)throw new FormatException("weights must be positive constants");
                    f=Scale(f,w.K,w.U);
                }
                if(g.Sense!=primary.Sense)f=Scale(f,-Q.One,Unit.One);   // mixed senses: everything expressed in the primary sense
                objUnit??=f.U;
                if(!f.U.Equals(objUnit))e.Add(new("objectives."+g.Id,$"unit {f.U} differs from {objUnit}: weights must convert every objective into one unit"));
                Add(objLin,f,1);
            }
            catch(FormatException ex){e.Add(new("objectives."+g.Id,ex.Message));}
        }
        if(e.Count>0)return (null,e);

        // rules
        foreach(var r in spec.Rules??[])
        {
            var where="rules."+r.Id;
            if(!IsName(r.Id)){e.Add(new(where,"invalid id"));continue;}
            Relation rel;List<Binder> over;Cond? cond;
            try{rel=ExprParser.ParseRelation(r.Rule);over=(r.Forall??[]).Select(ExprParser.ParseBinder).ToList();cond=r.Where is null?null:ExprParser.ParseCond(r.Where);}
            catch(FormatException ex){e.Add(new(where,ex.Message));continue;}
            if(over.Any(b=>!x.Sets.ContainsKey(b.Set))){e.Add(new(where,"forall over an unknown set"));continue;}
            if(over.Select(b=>b.Var).Distinct().Count()!=over.Count){e.Add(new(where,"an index name is bound twice"));continue;}
            _setOf=over.ToDictionary(b=>b.Var,b=>b.Set,StringComparer.Ordinal);
            foreach(var bind in Bindings(x,over,cond))
            {
                var tag=string.Join(",",over.Select(b=>$"{b.Var}={bind[b.Var]}"));
                try
                {
                    var l=Eval(x,rel.L,bind,where);var rr=Eval(x,rel.R,bind,where);
                    if(!l.U.Equals(rr.U)&&!(IsZero(l)||IsZero(rr)))throw new FormatException($"unit mismatch: {l.U} vs {rr.U}");
                    var d=new Lin();Add(d,l,1);Add(d,rr,-1);d.U=IsZero(l)?rr.U:l.U;
                    if(!d.HasVars)
                    {   // constant rule: must hold on the data itself, otherwise the environment is contradictory
                        bool ok=rel.Op switch{"<="=>d.K<=Q.Zero,">="=>d.K>=Q.Zero,_=>d.K==Q.Zero};
                        if(!ok)e.Add(new($"{where}[{tag}]","rule is false on the data itself (contradictory environment)"));
                        continue;
                    }
                    var cIdx=d.C.Keys.ToList();var cVal=cIdx.Select(k=>d.C[k]).ToList();var rhs=-d.K;
                    if(r.Soft)
                    {
                        if(r.Penalty is null)throw new FormatException("a soft rule needs a penalty");
                        var pen=Eval(x,ExprParser.ParseExpr(r.Penalty),bind,where+".penalty");if(pen.HasVars||pen.K<=Q.Zero)throw new FormatException("penalty must be a positive constant");
                        var penU=pen.U.Times(d.U);if(objUnit is not null&&!penU.Equals(objUnit))throw new FormatException($"penalty unit: violation {d.U} x penalty {pen.U} = {penU}, objective is {objUnit}");
                        foreach(var sign in rel.Op=="=="?new[]{1,-1}:rel.Op=="<="?new[]{1}:new[]{-1})
                        {
                            var sc=cols.Count;cols.Add(new($"violation.{r.Id}",[tag,sign>0?"+":"-"],false,d.U,r.Id));lo.Add(Q.Zero);hi.Add(null);ints.Add(false);
                            objLin.C[sc]=pen.K;   // internal minimisation: a violation always costs +penalty (not negated)
                            // <=: lhs - s <= rhs ; >=: lhs + s >= rhs
                            var cc=cIdx.Append(sc).ToArray();var vv=cVal.Append(sign>0?-Q.One:Q.One).ToArray();
                            rows.Add((cc,vv,sign>0?null:rhs,sign>0?rhs:null));info.Add(new(r.Id,tag,"soft",r.Source));
                        }
                    }
                    else{rows.Add((cIdx.ToArray(),cVal.ToArray(),rel.Op is ">=" or "=="?rhs:null,rel.Op is "<=" or "=="?rhs:null));info.Add(new(r.Id,tag,"hard",r.Source));}
                }
                catch(FormatException ex){e.Add(new($"{where}[{tag}]",ex.Message));if(e.Count>50)return (null,e);}
            }
        }
        if(e.Count>0)return (null,e);

        var b=new SparseBuilder(spec.Name,false);
        for(int j=0;j<cols.Count;j++)
        {
            var c=objLin.C.GetValueOrDefault(j,Q.Zero);if(negate&&cols[j].SoftOf is null)c=-c;
            b.AddColumn(lo[j],hi[j],ints[j],c);
        }
        b.SetObjectiveOffset(negate?-objLin.K:objLin.K);
        for(int i=0;i<rows.Count;i++)b.AddRow(rows[i].C,rows[i].V,rows[i].L,rows[i].H);
        var notes=new List<string>{$"{cols.Count} columns, {rows.Count} rows from {spec.Rules?.Count??0} rules"};
        return (new CompiledModel{Model=b.Build(),Cols=cols,Rows=info,Negated=negate,ObjectiveUnit=(objUnit??Unit.One).ToString(),ColIndex=x.Col,Spec=spec,Notes=notes,ActiveGoal=activeGoal,GoalLimits=goalLimits},e);
    }

    static bool IsZero(Lin l)=>l.Free;
    static bool IsName(string n)=>n.Length is >0 and <=64&&(char.IsAsciiLetter(n[0])||n[0]=='_')&&n.All(c=>char.IsAsciiLetterOrDigit(c)||c=='_');
    static void CheckUnit(Lin f,Unit u,string where,List<CompileError> e){if(!f.U.Equals(u)&&!IsZero(f))e.Add(new(where,$"unit {f.U}, expected {u}"));}
    static void Add(Lin a,Lin b,int sign)
    {
        foreach(var (k,v) in b.C){var n=a.C.GetValueOrDefault(k,Q.Zero)+(sign>0?v:-v);if(n==Q.Zero)a.C.Remove(k);else a.C[k]=n;}
        a.K+=sign>0?b.K:-b.K;
    }
    static Lin Scale(Lin f,Q s,Unit u,bool free=false){var r=new Lin{K=f.K*s,U=f.U.Times(u),Free=f.Free||free};foreach(var (k,v) in f.C){var n=v*s;if(n!=Q.Zero)r.C[k]=n;}return r;}

    static void ReadValues(JsonElement v,List<List<string>> dims,int d,List<string> prefix,Dictionary<string,Q> into,string where,List<CompileError> e)
    {
        if(d==dims.Count)
        {
            if(v.ValueKind!=JsonValueKind.Number)throw new FormatException($"value at [{string.Join(",",prefix)}] is not a number");
            into[string.Join("|",prefix)]=Q.Parse(v.GetRawText());return;
        }
        if(v.ValueKind==JsonValueKind.Object&&d==0)
        {   // map form: "e1|e2": number
            foreach(var p in v.EnumerateObject())
            {
                var parts=p.Name.Split('|');
                if(parts.Length!=dims.Count||parts.Where((s,i)=>!dims[i].Contains(s)).Any()){e.Add(new(where,$"key '{p.Name}' does not match the index sets"));continue;}
                if(p.Value.ValueKind!=JsonValueKind.Number){e.Add(new(where,$"value of '{p.Name}' is not a number"));continue;}
                if(!into.TryAdd(p.Name,Q.Parse(p.Value.GetRawText())))e.Add(new(where,$"duplicate key '{p.Name}'"));
            }
            return;
        }
        if(v.ValueKind!=JsonValueKind.Array||v.GetArrayLength()!=dims[d].Count)throw new FormatException($"dimension {d+1} must have {dims[d].Count} entries");
        int i=0;foreach(var item in v.EnumerateArray())ReadValues(item,dims,d+1,[..prefix,dims[d][i++]],into,where,e);
    }

    /// <summary>Every binding of the binders (cartesian product in set order), filtered by the condition.</summary>
    static IEnumerable<Dictionary<string,string>> Bindings(Ctx x,List<Binder> over,Cond? cond)
    {
        if(over.Select(b=>b.Var).Distinct().Count()!=over.Count)throw new FormatException("an index name is bound twice");
        IEnumerable<Dictionary<string,string>> Rec(int k,Dictionary<string,string> acc)
        {
            if(k==over.Count){if(cond is null||Test(x,cond,acc))yield return new(acc,StringComparer.Ordinal);yield break;}
            foreach(var el in x.Sets[over[k].Set]){acc[over[k].Var]=el;foreach(var r in Rec(k+1,acc))yield return r;}
            acc.Remove(over[k].Var);
        }
        return Rec(0,new(StringComparer.Ordinal));
    }

    /// <summary>Resolved index: the element of the set at the given position (shifts move along the ordered set).</summary>
    static string? Resolve(Ctx x,IndexExpr ix,Dictionary<string,string> bind,string set)
    {
        var el=x.Sets[set];
        if(ix.Var is null)return el.Contains(ix.Literal!)?ix.Literal:throw new FormatException($"'{ix.Literal}' is not an element of {set}");
        if(!bind.TryGetValue(ix.Var,out var cur))throw new FormatException($"index '{ix.Var}' is not bound");
        var pos=el.IndexOf(cur);if(pos<0)throw new FormatException($"index '{ix.Var}'={cur} is not an element of {set}");
        var np=pos+ix.Shift;return np>=0&&np<el.Count?el[np]:null;   // null: outside the set
    }
    static bool Test(Ctx x,Cond c,Dictionary<string,string> b)=>c switch
    {
        AndCond a=>Test(x,a.L,b)&&Test(x,a.R,b),OrCond o=>Test(x,o.L,b)||Test(x,o.R,b),NotCond n=>!Test(x,n.E,b),
        CmpCond k=>Compare(x,k,b),_=>throw new FormatException("unknown condition"),
    };
    /// <summary>Comparisons use positions in the ordered set (so 't &gt; 0' and 't &lt;= 3' work on time buckets); equality
    /// of two element names is textual.</summary>
    static bool Compare(Ctx x,CmpCond k,Dictionary<string,string> b)
    {
        (bool IsPos,int Pos,string Text) V(IndexExpr i)
        {
            if(i.Var is null)return int.TryParse(i.Literal,NumberStyles.None,CultureInfo.InvariantCulture,out var n)?(true,n,i.Literal!):(false,0,i.Literal!);
            if(!b.TryGetValue(i.Var,out var cur))throw new FormatException($"index '{i.Var}' is not bound");
            var setName=FindSetOf(x,i.Var,b);var pos=x.Sets[setName].IndexOf(cur)+i.Shift;return (true,pos,cur);
        }
        var (lp,l,lt)=V(k.L);var (rp,r,rt)=V(k.R);
        if(k.Op is "==" or "!=")
        {
            bool eq=lp&&rp?l==r:lt==rt;return k.Op=="=="?eq:!eq;
        }
        if(!(lp&&rp))throw new FormatException("ordering comparisons need positions or integers");
        return k.Op switch{"<"=>l<r,"<="=>l<=r,">"=>l>r,">="=>l>=r,_=>false};
    }
    // binders remember their set through a side table (index names are unique within a rule)
    [ThreadStatic] static Dictionary<string,string>? _setOf;
    static string FindSetOf(Ctx x,string var,Dictionary<string,string> b)=>_setOf is not null&&_setOf.TryGetValue(var,out var s)?s:throw new FormatException($"unknown set of index '{var}'");

    static Lin Eval(Ctx x,Node n,Dictionary<string,string> bind,string where)
    {
        switch(n)
        {
            case NumNode num:{var c=Lin.Const(num.Value,num.Unit);c.Free=num.Value==Q.Zero&&num.Unit.Equals(Unit.One);return c;}
            case NegNode neg:return Scale(Eval(x,neg.E,bind,where),-Q.One,Unit.One);
            case BinNode bn when bn.Op is '+' or '-':
            {
                var l=Eval(x,bn.L,bind,where);var r=Eval(x,bn.R,bind,where);
                if(!l.U.Equals(r.U)&&!IsZero(l)&&!IsZero(r))throw new FormatException($"cannot add {l.U} and {r.U}");
                var res=new Lin{U=IsZero(l)?r.U:l.U,Free=l.Free&&r.Free};Add(res,l,1);Add(res,r,bn.Op=='+'?1:-1);return res;
            }
            case BinNode bn:   // '*'
            {
                var l=Eval(x,bn.L,bind,where);var r=Eval(x,bn.R,bind,where);
                if(l.HasVars&&r.HasVars)throw new FormatException("product of two decision expressions is not linear (not supported; the rule is rejected, not approximated)");
                return l.HasVars?Scale(l,r.K,r.U,r.Free):Scale(r,l.K,l.U,l.Free);
            }
            case SumNode sn:
            {
                var acc=new Lin();Unit? u=null;
                var saved=_setOf;_setOf=new(saved??new(),StringComparer.Ordinal);foreach(var bd in sn.Over){if(!x.Sets.ContainsKey(bd.Set))throw new FormatException($"sum over unknown set '{bd.Set}'");_setOf[bd.Var]=bd.Set;}
                try
                {
                    var inner=new Dictionary<string,string>(bind,StringComparer.Ordinal);
                    foreach(var bb in BindingsFrom(x,sn.Over,sn.Where,inner))
                    {
                        var t=Eval(x,sn.Body,bb,where);
                        if(u is null&&!IsZero(t))u=t.U;else if(!IsZero(t)&&!t.U.Equals(u))throw new FormatException($"sum mixes units {u} and {t.U}");
                        Add(acc,t,1);
                    }
                }
                finally{_setOf=saved;}
                acc.U=u??Unit.One;acc.Free=u is null;return acc;
            }
            case RefNode rf:
            {
                if(x.Params.TryGetValue(rf.Name,out var p))
                {
                    if(rf.Index.Count!=p.Spec.Over.Count)throw new FormatException($"{rf.Name} takes {p.Spec.Over.Count} indices");
                    var key=new string[rf.Index.Count];
                    for(int i=0;i<key.Length;i++){var el=Resolve(x,rf.Index[i],bind,p.Spec.Over[i]);if(el is null)throw new FormatException($"{rf.Name}: index {i+1} falls outside {p.Spec.Over[i]} (guard it with a condition)");key[i]=el;}
                    if(!p.Values.TryGetValue(string.Join("|",key),out var val))throw new FormatException($"missing data {rf.Name}[{string.Join(",",key)}]");
                    return Lin.Const(val,p.Unit);
                }
                if(x.Vars.TryGetValue(rf.Name,out var v))
                {
                    if(rf.Index.Count!=v.Over.Count)throw new FormatException($"{rf.Name} takes {v.Over.Count} indices");
                    var key=new string[rf.Index.Count];
                    for(int i=0;i<key.Length;i++){var el=Resolve(x,rf.Index[i],bind,v.Over[i].Set);if(el is null)throw new FormatException($"{rf.Name}: index {i+1} falls outside {v.Over[i].Set} (guard it with a condition)");key[i]=el;}
                    var l=new Lin{U=v.Unit};l.C[x.Col[(rf.Name,string.Join("|",key))]]=Q.One;return l;
                }
                throw new FormatException($"unknown name '{rf.Name}' (not a parameter or variable of this environment)");
            }
            default:throw new FormatException("unsupported expression");
        }
    }

    static IEnumerable<Dictionary<string,string>> BindingsFrom(Ctx x,IReadOnlyList<Binder> over,Cond? cond,Dictionary<string,string> outer)
    {
        foreach(var b in over)if(outer.ContainsKey(b.Var))throw new FormatException($"index '{b.Var}' shadows an outer index");
        IEnumerable<Dictionary<string,string>> Rec(int k,Dictionary<string,string> acc)
        {
            if(k==over.Count){if(cond is null||Test(x,cond,acc))yield return new(acc,StringComparer.Ordinal);yield break;}
            foreach(var el in x.Sets[over[k].Set]){acc[over[k].Var]=el;foreach(var r in Rec(k+1,acc))yield return r;}
            acc.Remove(over[k].Var);
        }
        return Rec(0,outer);
    }
}
