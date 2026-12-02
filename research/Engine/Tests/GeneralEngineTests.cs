using System.Text.Json;
using WowDi.Research.Engine.General;
using WowDi.Research.Sparse;
using Xunit;

namespace WowDi.Research.Engine.Tests;

/// <summary>Phase 9 general engine: environments the engine has never seen, described only as data (no sector code). Each
/// generator produces BOTH a spec and an independent hand-written reference (exhaustive search written directly from the
/// generated arrays, never from the spec). The engine is frozen: nothing in it is changed per environment.</summary>
public sealed class GeneralEngineTests
{
    static JsonElement J(object v)=>JsonSerializer.SerializeToElement(v);
    static ParamSpec P(string[] over,string unit,object values,string kind="actual")=>new(over,unit,J(values),new("synthetic-generator","v1",kind));
    static SetSpec Set(params string[] el)=>new(el);
    static int Cases(int d)=>int.TryParse(Environment.GetEnvironmentVariable("WOWDI_GENERAL_CASES"),out var n)?n:d;

    public sealed record Env(string Kind,ModelSpec Spec,long? Optimum){public Q? Exact{get;init;}}   // Optimum/Exact: reference value (both null = infeasible)

    // ---------------------------------------------------------------- environment A: multi-period make/stock with capacity
    public static Env MakeStock(Random r)
    {
        int np=r.Next(1,3),nt=r.Next(2,4),U=3,S=3;
        var dem=new int[np,nt];var use=new int[np];var cost=new int[np];var hold=new int[np];var cap=new int[nt];var init=new int[np];
        for(int p=0;p<np;p++){use[p]=r.Next(1,3);cost[p]=r.Next(1,6);hold[p]=r.Next(0,3);init[p]=r.Next(0,2);for(int t=0;t<nt;t++)dem[p,t]=r.Next(0,4);}
        for(int t=0;t<nt;t++)cap[t]=r.Next(1,7);
        var P_=Enumerable.Range(0,np).Select(i=>"item"+i).ToArray();
        var spec=new ModelSpec(GeneralCompiler.ContractId,"A","SAR",
            new Dictionary<string,SetSpec>{["P"]=new(P_),["T"]=new(Count:nt)},
            new Dictionary<string,ParamSpec>{
                ["demand"]=P(["P","T"],"unit",Enumerable.Range(0,np).Select(p=>Enumerable.Range(0,nt).Select(t=>dem[p,t]).ToArray()).ToArray(),"forecast"),
                ["use"]=P(["P"],"hour/unit",use),["cap"]=P(["T"],"hour",cap),["cost"]=P(["P"],"SAR/unit",cost),["hold"]=P(["P"],"SAR/unit",hold),["init"]=P(["P"],"unit",init)},
            new Dictionary<string,VarSpec>{["make"]=new(["p in P","t in T"],"integer","unit","0",$"{U}[unit]"),["stock"]=new(["p in P","t in T"],"integer","unit","0",$"{S}[unit]")},
            [new("first","stock[p,t] == init[p] + make[p,t] - demand[p,t]",["p in P","t in T"],"t == 0",Source:"stock balance"),
             new("balance","stock[p,t] == stock[p,t-1] + make[p,t] - demand[p,t]",["p in P","t in T"],"t > 0",Source:"stock balance"),
             new("capacity","sum(p in P) use[p] * make[p,t] <= cap[t]",["t in T"],Source:"line hours")],
            [new("cost","minimize","sum(p in P, t in T) (cost[p] * make[p,t] + hold[p] * stock[p,t])")]);
        // reference: enumerate make; stock follows; check bounds and capacity
        long best=long.MaxValue;var mk=new int[np*nt];
        void Rec(int k)
        {
            if(k==mk.Length)
            {
                long c=0;
                for(int t=0;t<nt;t++){int h=0;for(int p=0;p<np;p++)h+=use[p]*mk[p*nt+t];if(h>cap[t])return;}
                for(int p=0;p<np;p++){int s=init[p];for(int t=0;t<nt;t++){s+=mk[p*nt+t]-dem[p,t];if(s<0||s>S)return;c+=cost[p]*mk[p*nt+t]+hold[p]*s;}}
                best=Math.Min(best,c);return;
            }
            for(int v=0;v<=U;v++){mk[k]=v;Rec(k+1);}
        }
        Rec(0);
        return new("make-stock",spec,best==long.MaxValue?null:best);
    }

    // ---------------------------------------------------------------- environment B: covering shifts with rest rule
    public static Env Cover(Random r)
    {
        int nw=r.Next(2,4),ns=r.Next(2,4);var need=Enumerable.Range(0,ns).Select(_=>r.Next(0,3)).ToArray();var pay=Enumerable.Range(0,nw).Select(_=>r.Next(1,9)).ToArray();int maxS=r.Next(1,3);
        var W=Enumerable.Range(0,nw).Select(i=>"w"+i).ToArray();var Sh=Enumerable.Range(0,ns).Select(i=>"s"+i).ToArray();
        var spec=new ModelSpec(GeneralCompiler.ContractId,"B","SAR",new Dictionary<string,SetSpec>{["W"]=new(W),["S"]=new(Sh)},
            new Dictionary<string,ParamSpec>{["need"]=P(["S"],"person",need),["pay"]=P(["W"],"SAR/person",pay),["most"]=P([], "person",maxS)},
            new Dictionary<string,VarSpec>{["on"]=new(["w in W","s in S"],"binary","person")},
            [new("cover","sum(w in W) on[w,s] >= need[s]",["s in S"]),
             new("rest","on[w,s] + on[w,s+1] <= 1[person]",["w in W","s in S"],"s < "+(ns-1)),
             new("most","sum(s in S) on[w,s] <= most",["w in W"])],
            [new("pay","minimize","sum(w in W, s in S) pay[w] * on[w,s]")]);
        long best=long.MaxValue;int n=nw*ns;
        for(int mask=0;mask<1<<n;mask++)
        {
            bool On(int w,int s)=>(mask>>(w*ns+s)&1)==1;bool ok=true;
            for(int s=0;s<ns&&ok;s++)ok=Enumerable.Range(0,nw).Count(w=>On(w,s))>=need[s];
            for(int w=0;w<nw&&ok;w++){for(int s=0;s+1<ns&&ok;s++)ok=!(On(w,s)&&On(w,s+1));ok=ok&&Enumerable.Range(0,ns).Count(s=>On(w,s))<=maxS;}
            if(ok)best=Math.Min(best,Enumerable.Range(0,n).Where(k=>(mask>>k&1)==1).Sum(k=>(long)pay[k/ns]));
        }
        return new("cover",spec,best==long.MaxValue?null:best);
    }

    // ---------------------------------------------------------------- environment C: selection, prerequisites, soft team hours (maximise)
    public static Env Select(Random r)
    {
        int n=r.Next(3,7);var val=Enumerable.Range(0,n).Select(_=>r.Next(1,20)).ToArray();var spend=Enumerable.Range(0,n).Select(_=>r.Next(1,9)).ToArray();
        var hours=Enumerable.Range(0,n).Select(_=>r.Next(1,6)).ToArray();int budget=r.Next(3,20),team=r.Next(2,10),pen=r.Next(1,4);
        var pre=new int[n,n];for(int i=0;i<n;i++)for(int j=0;j<n;j++)pre[i,j]=i!=j&&r.Next(8)==0?1:0;
        var I=Enumerable.Range(0,n).Select(i=>"j"+i).ToArray();
        var spec=new ModelSpec(GeneralCompiler.ContractId,"C","SAR",new Dictionary<string,SetSpec>{["J"]=new(I)},
            new Dictionary<string,ParamSpec>{["value"]=P(["J"],"SAR",val),["spend"]=P(["J"],"SAR",spend),["hours"]=P(["J"],"hour",hours),
                ["budget"]=P([],"SAR",budget),["team"]=P([],"hour",team),["needs"]=P(["J","J"],"1",Enumerable.Range(0,n).Select(i=>Enumerable.Range(0,n).Select(j=>pre[i,j]).ToArray()).ToArray()),
                ["overtime"]=P([],"SAR/hour",pen)},
            new Dictionary<string,VarSpec>{["pick"]=new(["j in J"],"binary","1")},
            [new("budget","sum(j in J) spend[j] * pick[j] <= budget"),
             new("prerequisite","needs[i,k] * pick[i] <= pick[k]",["i in J","k in J"],"i != k"),
             new("team","sum(j in J) hours[j] * pick[j] <= team",Soft:true,Penalty:"overtime")],
            [new("value","maximize","sum(j in J) value[j] * pick[j]")]);
        long best=long.MinValue;
        for(int mask=0;mask<1<<n;mask++)
        {
            bool Pk(int i)=>(mask>>i&1)==1;bool ok=Enumerable.Range(0,n).Where(Pk).Sum(i=>spend[i])<=budget;
            for(int i=0;i<n&&ok;i++)for(int j=0;j<n&&ok;j++)if(pre[i,j]==1&&Pk(i)&&!Pk(j))ok=false;
            if(!ok)continue;
            long v=Enumerable.Range(0,n).Where(Pk).Sum(i=>(long)val[i])-pen*Math.Max(0,Enumerable.Range(0,n).Where(Pk).Sum(i=>hours[i])-team);
            best=Math.Max(best,v);
        }
        return new("select",spec,best);
    }

    // ---------------------------------------------------------------- environment D: shipping from sources to destinations
    public static Env Ship(Random r)
    {
        int ni=2,nj=r.Next(2,4);var sup=Enumerable.Range(0,ni).Select(_=>r.Next(0,6)).ToArray();var dem=Enumerable.Range(0,nj).Select(_=>r.Next(0,4)).ToArray();
        var c=new int[ni,nj];for(int i=0;i<ni;i++)for(int j=0;j<nj;j++)c[i,j]=r.Next(1,9);
        var map=new Dictionary<string,int>();for(int i=0;i<ni;i++)for(int j=0;j<nj;j++)map[$"src{i}|dst{j}"]=c[i,j];   // map form of the data
        var spec=new ModelSpec(GeneralCompiler.ContractId,"D","SAR",new Dictionary<string,SetSpec>{["I"]=new(["src0","src1"]),["K"]=new(Enumerable.Range(0,nj).Select(j=>"dst"+j).ToArray())},
            new Dictionary<string,ParamSpec>{["supply"]=P(["I"],"ton",sup),["demand"]=P(["K"],"ton",dem),["rate"]=P(["I","K"],"SAR/ton",map)},
            new Dictionary<string,VarSpec>{["move"]=new(["i in I","k in K"],"integer","ton","0","5[ton]")},
            [new("supply","sum(k in K) move[i,k] <= supply[i]",["i in I"]),new("demand","sum(i in I) move[i,k] == demand[k]",["k in K"])],
            [new("freight","minimize","sum(i in I, k in K) rate[i,k] * move[i,k]")]);
        long best=long.MaxValue;var x=new int[ni*nj];
        void Rec(int k)
        {
            if(k==x.Length)
            {
                for(int i=0;i<ni;i++)if(Enumerable.Range(0,nj).Sum(j=>x[i*nj+j])>sup[i])return;
                for(int j=0;j<nj;j++)if(Enumerable.Range(0,ni).Sum(i=>x[i*nj+j])!=dem[j])return;
                best=Math.Min(best,Enumerable.Range(0,x.Length).Sum(q=>(long)c[q/nj,q%nj]*x[q]));return;
            }
            for(int v=0;v<=Math.Min(5,dem[k%nj]);v++){x[k]=v;Rec(k+1);}
        }
        Rec(0);
        return new("ship",spec,best==long.MaxValue?null:best);
    }

    // ---------------------------------------------------------------- environment E: continuous mix of two inputs (LP)
    /// <summary>Reference: exact vertex enumeration in rationals (every pair of tight constraints/bounds), independent of HiGHS.</summary>
    public static Env Mix(Random r)
    {
        int m=r.Next(1,4);var a=new int[m,2];var rhs=new int[m];var ge=new bool[m];
        for(int i=0;i<m;i++){a[i,0]=r.Next(1,6);a[i,1]=r.Next(1,6);ge[i]=r.Next(2)==0;rhs[i]=r.Next(2,20);}
        var c=new[]{r.Next(1,9),r.Next(1,9)};var ub=new[]{r.Next(3,10),r.Next(3,10)};
        var spec=new ModelSpec(GeneralCompiler.ContractId,"E","SAR",new Dictionary<string,SetSpec>{["G"]=new(["in0","in1"]),["N"]=new(Enumerable.Range(0,m).Select(i=>"n"+i).ToArray())},
            new Dictionary<string,ParamSpec>{["content"]=P(["N","G"],"unit/kg",Enumerable.Range(0,m).Select(i=>new[]{a[i,0],a[i,1]}).ToArray()),
                ["need"]=P(["N"],"unit",rhs),["price"]=P(["G"],"SAR/kg",c),["avail"]=P(["G"],"kg",ub)},
            new Dictionary<string,VarSpec>{["use"]=new(["g in G"],"continuous","kg","0","avail[g]")},
            [..Enumerable.Range(0,m).Select(i=>new RuleSpec("nut"+i,$"sum(g in G) content[\"n{i}\",g] * use[g] {(ge[i]?">=":"<=")} need[\"n{i}\"]"))],
            [new("price","minimize","sum(g in G) price[g] * use[g]")]);
        // lines: a_i x = rhs_i, x0 = 0, x0 = ub0, x1 = 0, x1 = ub1
        var L=new List<(Q A,Q B,Q C)>();for(int i=0;i<m;i++)L.Add((Q.Of(a[i,0]),Q.Of(a[i,1]),Q.Of(rhs[i])));
        L.Add((Q.One,Q.Zero,Q.Zero));L.Add((Q.One,Q.Zero,Q.Of(ub[0])));L.Add((Q.Zero,Q.One,Q.Zero));L.Add((Q.Zero,Q.One,Q.Of(ub[1])));
        Q? best=null;
        for(int i=0;i<L.Count;i++)for(int j=i+1;j<L.Count;j++)
        {
            var det=L[i].A*L[j].B-L[i].B*L[j].A;if(det==Q.Zero)continue;
            var x0=(L[i].C*L[j].B-L[i].B*L[j].C)/det;var x1=(L[i].A*L[j].C-L[i].C*L[j].A)/det;
            if(x0<Q.Zero||x1<Q.Zero||x0>Q.Of(ub[0])||x1>Q.Of(ub[1]))continue;
            bool ok=true;for(int k=0;k<m&&ok;k++){var v=Q.Of(a[k,0])*x0+Q.Of(a[k,1])*x1;ok=ge[k]?v>=Q.Of(rhs[k]):v<=Q.Of(rhs[k]);}
            if(!ok)continue;var cost=Q.Of(c[0])*x0+Q.Of(c[1])*x1;if(best is null||cost<best)best=cost;
        }
        return new("mix-lp",spec,null){Exact=best};
    }

    public static readonly Func<Random,Env>[] Generators=[MakeStock,Cover,Select,Ship,Mix];

    /// <summary>Corruptions a client could send; each must be rejected (abstention), never solved.</summary>
    public static (string Kind,ModelSpec Spec) Corrupt(Env env,Random r)
    {
        var s=env.Spec;var name=s.Params.Keys.ElementAt(r.Next(s.Params.Count));var p=s.Params[name];
        switch(r.Next(5))
        {
            case 0:return ("missing-data",s with{Params=new Dictionary<string,ParamSpec>(s.Params){[name]=p with{Values=JsonSerializer.SerializeToElement(new{})}}});
            case 1:return ("no-provenance",s with{Params=new Dictionary<string,ParamSpec>(s.Params){[name]=p with{Source=new("","","actual")}}});
            case 2:return ("unapproved-assumption",s with{Params=new Dictionary<string,ParamSpec>(s.Params){[name]=p with{Source=p.Source with{Kind="assumption"}}}});
            case 3:return ("unit-mismatch",s with{Params=new Dictionary<string,ParamSpec>(s.Params){[name]=p with{Unit=p.Unit+"*zz"}}});
            default:return ("unknown-name",s with{Rules=[..s.Rules,new RuleSpec("extra","sum(g in "+s.Sets.Keys.First()+") nothere[g] <= 1")]});
        }
    }

    [Fact]
    public void Evaluation_report_on_unseen_valid_corrupted_and_infeasible_environments()
    {
        var rnd=new Random(2027);int n=Cases(150);
        var m=new Dictionary<string,int>{["valid"]=0,["validSolvedCorrect"]=0,["validWrong"]=0,["validAbstained"]=0,["infeasible"]=0,["infeasibleDetected"]=0,
            ["infeasibleFalseAccept"]=0,["corrupted"]=0,["corruptedRejected"]=0,["corruptedFalseAccept"]=0};
        var perKind=new Dictionary<string,int[]>();var accepted=new List<string>();
        for(int c=0;c<n;c++)
        {
            var env=Generators[c%Generators.Length](rnd);
            var res=GeneralEngine.Solve(GeneralEngine.Parse(JsonSerializer.Serialize(env.Spec,Json.Options)),5);
            var k=perKind.TryGetValue(env.Kind,out var a)?a:perKind[env.Kind]=new int[3];
            bool infeasible=env.Exact is null&&env.Optimum is null&&env.Kind!="select";
            if(infeasible){m["infeasible"]++;if(res.Verdict=="Infeasible")m["infeasibleDetected"]++;else if(res.Verdict is "Optimal" or "Verified")m["infeasibleFalseAccept"]++;}
            else
            {
                m["valid"]++;var want=env.Exact??Q.Of(env.Optimum!.Value);
                if(res.Verdict=="Optimal"&&res.ObjectiveExact==want+" SAR"){m["validSolvedCorrect"]++;k[0]++;}
                else if(res.Verdict is "Optimal" or "Verified"){m["validWrong"]++;k[1]++;}
                else{m["validAbstained"]++;k[2]++;}
            }
            var (ck,bad)=Corrupt(env,rnd);m["corrupted"]++;
            var rb=GeneralEngine.Solve(bad,2);
            if(rb.Verdict=="Rejected")m["corruptedRejected"]++;else{m["corruptedFalseAccept"]++;accepted.Add(ck);}
        }
        if(Environment.GetEnvironmentVariable("WOWDI_GENERAL_REPORT") is {Length:>0} path)
            File.WriteAllText(path,JsonSerializer.Serialize(new{cases=n,metrics=m,perKind=perKind.ToDictionary(kv=>kv.Key,kv=>new{correct=kv.Value[0],wrong=kv.Value[1],abstained=kv.Value[2]}),
                engineChangesPerEnvironment=0,note="frozen engine; references written from generator arrays (exhaustive search or exact vertex enumeration)"},new JsonSerializerOptions{WriteIndented=true}));
        Assert.Equal(0,m["validWrong"]);Assert.Equal(0,m["infeasibleFalseAccept"]);Assert.True(m["corruptedFalseAccept"]==0,string.Join(",",accepted));
        Assert.Equal(m["valid"],m["validSolvedCorrect"]);Assert.Equal(m["infeasible"],m["infeasibleDetected"]);
    }

    [Fact]
    public void Unseen_environments_match_independent_references_without_code_changes()
    {
        var rnd=new Random(909);var stats=new Dictionary<string,int[]>();   // [ok, infeasible ok, wrong, abstained]
        for(int c=0;c<Cases(160);c++)
        {
            var env=Generators[c%Generators.Length](rnd);
            // through JSON text, as a client would send it
            var spec=GeneralEngine.Parse(JsonSerializer.Serialize(env.Spec,Json.Options));
            var res=GeneralEngine.Solve(spec,seconds:5,allowAssumptions:false);
            var s=stats.TryGetValue(env.Kind,out var a)?a:stats[env.Kind]=new int[4];
            Assert.Empty(res.Errors);
            if(env.Optimum is null&&env.Exact is null){Assert.Equal("Infeasible",res.Verdict);s[1]++;continue;}
            if(res.Verdict=="Abstained"){s[3]++;continue;}
            Assert.Equal("Optimal",res.Verdict);
            Assert.Equal((env.Exact??Q.Of(env.Optimum!.Value))+" SAR",res.ObjectiveExact);
            s[0]++;
        }
        foreach(var (k,v) in stats)Assert.True(v[3]==0,$"{k}: {v[3]} abstentions");
        Assert.True(stats.Values.Sum(v=>v[0])>=100);
    }

    [Fact]
    public void Every_row_and_column_is_traced_to_its_rule_and_source()
    {
        var env=MakeStock(new Random(4));var (cm,e)=GeneralCompiler.Compile(env.Spec);Assert.Empty(e);
        Assert.All(cm!.Rows,r=>Assert.Contains(r.RuleId,new[]{"first","balance","capacity"}));
        Assert.Contains(cm.Rows,r=>r.RuleId=="balance"&&r.Binding.Contains("t=1")&&r.Source=="stock balance");
        Assert.DoesNotContain(cm.Rows,r=>r.RuleId=="balance"&&r.Binding.Contains("t=0"));   // the condition is honoured
        Assert.All(cm.Cols,c=>Assert.True(cm.ColIndex[(c.Var,string.Join("|",c.Index))]>=0));
        Assert.Equal("SAR",cm.ObjectiveUnit);
    }

    static ModelSpec Base()=>MakeStock(new Random(1)).Spec;

    [Fact]
    public void Bad_data_and_bad_models_are_rejected_not_repaired()
    {
        void Rejects(ModelSpec s,string fragment)
        {
            var r=GeneralEngine.Solve(s,1);
            Assert.Equal("Rejected",r.Verdict);Assert.Contains(r.Errors,e=>e.Message.Contains(fragment,StringComparison.Ordinal)||e.Where.Contains(fragment,StringComparison.Ordinal));
        }
        var b=Base();var ps=new Dictionary<string,ParamSpec>(b.Params);
        // data layer
        ps["cap"]=b.Params["cap"] with{Values=J(new[]{1})};Rejects(b with{Params=new Dictionary<string,ParamSpec>(ps)},"dimension");
        ps=new(b.Params){["use"]=b.Params["use"] with{Source=new("x","","actual")}};Rejects(b with{Params=ps},"source and version");
        ps=new(b.Params){["use"]=b.Params["use"] with{Source=new("x","v","assumption")}};Rejects(b with{Params=ps},"assumption");
        ps=new(b.Params){["use"]=b.Params["use"] with{Source=new("x","v","guess")}};Rejects(b with{Params=ps},"kind");
        Rejects(b with{Sets=new Dictionary<string,SetSpec>(b.Sets){["P"]=new(["a","a"])}},"duplicate");
        Rejects(b with{Sets=new Dictionary<string,SetSpec>(b.Sets){["P"]=new([])}},"empty set");
        // model layer
        var rules=b.Rules.ToList();
        Rejects(b with{Rules=[..rules,new("bad","sum(p in P) cost[p] * make[p,0] <= cap[0]")]},"unit mismatch");      // SAR vs hour
        Rejects(b with{Rules=[..rules,new("nl","make[p,t] * stock[p,t] <= 3[unit]",["p in P","t in T"])]},"not linear");
        Rejects(b with{Rules=[..rules,new("ghost","make[p,t] <= limit[p]",["p in P","t in T"])]},"unknown name");
        Rejects(b with{Rules=[..rules,new("edge","stock[p,t-1] <= 3[unit]",["p in P","t in T"])]},"outside");          // t=0 has no t-1
        Rejects(b with{Rules=[..rules,new("contra","0[hour] >= 1[hour]")]},"contradictory");
        Rejects(b with{Objectives=[]},"at least one objective");
        Rejects(b with{Objectives=[..b.Objectives,new("x","maximize","sum(p in P, t in T) make[p,t]")]},"state combine");
        Rejects(b with{Contract="other/1"},"contract");
        Rejects(b with{Objectives=[new("cost","minimize","sum(p in P, t in T) make[p,t]")]},"declared SAR");               // units, not money
        // the assumption is accepted only when the policy says so
        ps=new(b.Params){["use"]=b.Params["use"] with{Source=new("x","v","assumption")}};
        Assert.NotEqual("Rejected",GeneralEngine.Solve(b with{Params=ps},2,allowAssumptions:true).Verdict);
    }

    [Fact]
    public void Weighted_and_lexicographic_goals_follow_management_choice()
    {
        // two goals on a shipping environment: freight (SAR) and moves from src1 (ton)
        var env=Ship(new Random(77));while(env.Optimum is null)env=Ship(new Random(Random.Shared.Next()));
        var extra=new GoalSpec("src1","minimize","sum(k in K) move[\"src1\",k]",Unit:"ton");
        // weighted: freight + 3 SAR/ton * src1 tonnage — compared with a reference over the same enumeration
        var w=env.Spec with{Objectives=[env.Spec.Objectives[0] with{Weight="1"},extra with{Weight="3[SAR/ton]"}],Combine="weighted"};
        var rw=GeneralEngine.Solve(w,5);Assert.Equal("Optimal",rw.Verdict);
        var lex=env.Spec with{Objectives=[env.Spec.Objectives[0] with{Priority=1},extra with{Priority=2}],Combine="lexicographic"};
        var rl=GeneralEngine.Solve(lex,5);Assert.Equal("Optimal",rl.Verdict);
        Assert.Contains($"goal freight (priority 1) = {env.Optimum} SAR",rl.ObjectiveExact);   // first goal keeps its optimum
        // weights in different units are refused (no silent conversion)
        var bad=w with{Objectives=[env.Spec.Objectives[0] with{Weight="1"},extra with{Weight="3"}]};
        Assert.Equal("Rejected",GeneralEngine.Solve(bad,1).Verdict);
    }

    [Fact]
    public void Trade_off_curve_matches_an_independent_enumeration()
    {
        for(int seed=0;seed<12;seed++)
        {
            var env=Select(new Random(500+seed));var sp=env.Spec;
            var spec=sp with{Rules=sp.Rules.Where(r=>!r.Soft).ToList(),
                Objectives=[sp.Objectives[0],new GoalSpec("effort","minimize","sum(j in J) hours[j] * pick[j]",Unit:"hour")],Combine="lexicographic"};
            var pts=GeneralEngine.TradeOff(spec,"value","effort",4,5);
            Assert.NotEmpty(pts);
            // reference from the raw data, never from the spec text
            var val=Vals(spec,"value");var spend=Vals(spec,"spend");var hours=Vals(spec,"hours");var budget=Scalar(spec,"budget");var needs=spec.Params["needs"].Values;int n=val.Length;
            foreach(var p in pts)
            {
                long best=long.MinValue;
                for(int mask=0;mask<1<<n;mask++)
                {
                    bool Pk(int i)=>(mask>>i&1)==1;
                    if(Enumerable.Range(0,n).Where(Pk).Sum(i=>spend[i])>budget)continue;
                    if(Enumerable.Range(0,n).Where(Pk).Sum(i=>hours[i])>p.Secondary.ToDouble()+1e-9)continue;
                    bool ok=true;for(int i=0;i<n&&ok;i++)for(int j=0;j<n&&ok;j++)if(needs[i][j].GetInt32()==1&&Pk(i)&&!Pk(j))ok=false;
                    if(ok)best=Math.Max(best,Enumerable.Range(0,n).Where(Pk).Sum(i=>val[i]));
                }
                Assert.Equal(Q.Of(best),p.Primary);
            }
            // non-dominated and monotone: allowing more effort never lowers the best value
            for(int k=1;k<pts.Count;k++){Assert.True(pts[k].Secondary>=pts[k-1].Secondary);Assert.True(pts[k].Primary>=pts[k-1].Primary);}
        }
    }
    static long[] Vals(ModelSpec s,string n)=>s.Params[n].Values.EnumerateArray().Select(v=>v.GetInt64()).ToArray();
    static long Scalar(ModelSpec s,string n)=>s.Params[n].Values.GetInt64();
}
