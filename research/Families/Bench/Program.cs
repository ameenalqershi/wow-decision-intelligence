using System.Text.Json;
using WowDi.Research.Families;

// RESEARCH bench for phase-5 families. Every reported objective is re-verified exactly by the family verifier;
// engine statuses/bounds are recorded as claims only. One JSON line per run on stdout, prefixed RESULT.
var json=new JsonSerializerOptions{NumberHandling=System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals};
void Emit(object o)=>Console.WriteLine("RESULT "+JsonSerializer.Serialize(o,json));
var inv=System.Globalization.CultureInfo.InvariantCulture;
int invalid=0;   // any result rejected by an exact verifier makes the run fail (CI must not pass silently)

switch(args[0])
{
    case "taillard-validate":
        foreach(var t in Taillard.All){var f=t.Instance();var lb=FlowShopVerifier.TaillardBound(f);var lb2=FlowShopVerifier.TwoMachineBound(f);var neh=FlowShopVerifier.Check(f,FlowShopSearch.Neh(f)).Makespan;
            Emit(new{t.Name,t.Jobs,t.Machines,computedLb=lb,twoMachineLb=lb2,bestLb=Math.Max(lb,lb2),publishedLb=t.PublishedLb,lbMatches=lb==t.PublishedLb,neh,t.Bks,nehAboveBks=neh>=t.Bks});}
        break;
    case "flowshop":
    {   // flowshop <name|all> <seconds> <seed>
        double secs=double.Parse(args[2],inv);int seed=int.Parse(args[3],inv);
        foreach(var t in Taillard.All.Where(t=>args[1]=="all"||t.Name==args[1]||t.Class==args[1]))
        {
            var f=t.Instance();var lb=FlowShopVerifier.LowerBound(f);
            var ig=FlowShopSearch.IteratedGreedy(f,TimeSpan.FromSeconds(secs),seed);
            var v=FlowShopVerifier.Check(f,ig.Permutation,ig.Makespan);
            var o=Outcome.Classify("flowshop",t.Name,"neh+iterated-greedy",true,v.Valid,v.Makespan,lb,ig.Seconds,null,ig.SecondsToBest,v.Detail);
            if(o.Evidence==Evidence.Invalid)invalid++;
            Emit(new{o,t.Bks,gapToBksPercent=100.0*(v.Makespan-t.Bks)/t.Bks,ig.NehMakespan,ig.Iterations,seed});
            var cp=FlowShopCpSat.Solve(f,secs,1,null,seed);var oc=Score(f,t,cp,"cp-sat(1 worker)",lb);if(oc.Evidence==Evidence.Invalid)invalid++;
            Emit(new{o=oc,t.Bks,engineStatus=cp.Status,engineBound=cp.EngineBound,seed});
            invalid+=Hybrid(f,t,secs,seed,lb);
        }
        break;
    }
    case "solomon":
    {   // solomon <file> <seconds> <seed> [customers]
        var p=Vrptw.ParseSolomon(args[1],args.Length>4?int.Parse(args[4],inv):null);double secs=double.Parse(args[2],inv);int seed=int.Parse(args[3],inv);
        Solomon.Reference.TryGetValue(p.Name,out var reference);
        var a=VrptwAlns.Solve(p,TimeSpan.FromSeconds(secs),seed);
        var va=a.Routes is null?null:VrptwVerifier.Check(p,a.Routes,a.Distance);if(va is {Valid:false})invalid++;
        Emit(new{o=Outcome.Classify("vrptw",p.Name,"alns",a.Routes is not null,va?.Valid==true,va?.Distance??0,null,a.Seconds,a.SecondsToFirst,a.SecondsToBest,va?.Detail??"no complete solution"),
            routes=va?.Routes,a.Iterations,reference,gapToReferencePercent=va?.Valid==true&&reference>0?100.0*(va.Distance-reference)/reference:(double?)null,seed});
        var r=VrptwOrTools.Solve(p,secs);
        var vr=r.Routes is null?null:VrptwVerifier.Check(p,r.Routes,r.Distance);if(vr is {Valid:false})invalid++;
        Emit(new{o=Outcome.Classify("vrptw",p.Name,"ortools-routing-gls",r.Routes is not null,vr?.Valid==true,vr?.Distance??0,null,r.Seconds,null,null,vr?.Detail??r.Status),
            routes=vr?.Routes,engineStatus=r.Status,reference,gapToReferencePercent=vr?.Valid==true&&reference>0?100.0*(vr.Distance-reference)/reference:(double?)null,seed});
        break;
    }
    case "cpsat-limit":   // cpsat-limit <instance> <limit> <workers>: in-process overrun
    {
        var f=Inst(args[1]);double lim=double.Parse(args[2],inv);int w=int.Parse(args[3],inv);
        var sw=System.Diagnostics.Stopwatch.StartNew();var r=CpSatLimits.Run(f,lim,w,null);var total=sw.Elapsed.TotalSeconds;
        Emit(new{instance=args[1],jobs=f.Jobs,machines=f.Machines,limit=lim,workers=w,r.BuildSeconds,r.SolveSeconds,totalSeconds=total,
            solveOverrunSeconds=r.SolveSeconds-lim,totalOverrunSeconds=total-lim,r.Status,r.Makespan,r.Solutions,peakWorkingSetMB=Environment.WorkingSet/1048576.0});
        break;
    }
    case "cpsat-child": CpSatLimits.Run(Inst(args[1]),double.Parse(args[2],inv),int.Parse(args[3],inv),args[4]);break;
    case "cpsat-kill":    // cpsat-kill <instance> <limit> <grace> <workers>
        Emit(CpSatLimits.Kill(Inst(args[1]),args[1],double.Parse(args[2],inv),double.Parse(args[3],inv),int.Parse(args[4],inv),typeof(Taillard).Assembly.Location));break;
    case "flowshop-hybrid":   // equal-budget hybrid only: IG for half the budget, CP-SAT warm-started for the other half
    {
        double secs=double.Parse(args[2],inv);int seed=int.Parse(args[3],inv);
        foreach(var t in Taillard.All.Where(t=>args[1]=="all"||t.Name==args[1]||t.Class==args[1]))
        {
            var f=t.Instance();var lb=FlowShopVerifier.LowerBound(f);
            var cp=FlowShopCpSat.Solve(f,secs,1,null,seed);var oc=Score(f,t,cp,"cp-sat equal wall",lb);if(oc.Evidence==Evidence.Invalid)invalid++;
            Emit(new{o=oc,t.Bks,engineStatus=cp.Status,engineBound=cp.EngineBound,seed});
            invalid+=Hybrid(f,t,secs,seed,lb);
        }
        break;
    }
    case "flowshop-bnb":   // flowshop-bnb <name|class> <igSeconds> <bnbSeconds>
    {
        double ig=double.Parse(args[2],inv),lim=double.Parse(args[3],inv);
        foreach(var t in Taillard.All.Where(t=>t.Name==args[1]||t.Class==args[1]))
        {
            var f=t.Instance();var lb=FlowShopVerifier.LowerBound(f);var g=FlowShopSearch.IteratedGreedy(f,TimeSpan.FromSeconds(ig),1);
            var r=FlowShopBnB.Solve(f,g.Permutation,g.Makespan,TimeSpan.FromSeconds(lim));
            var v=FlowShopVerifier.Check(f,r.Permutation,r.Best);if(!v.Valid)invalid++;
            var o=Outcome.Classify("flowshop",t.Name,"IG+branch-and-bound",true,v.Valid,v.Makespan,r.Proven?r.Best:Math.Max(lb,r.RootBound),ig+r.Seconds,null,null,
                r.Proven?"tree exhausted":"limit reached");
            Emit(new{o,t.Bks,igMakespan=g.Makespan,proven=r.Proven,r.Nodes,bnbSeconds=r.Seconds,rootBound=r.RootBound});
        }
        break;
    }
    case "vrptw-bound":   // vrptw-bound <file> <alnsSeconds> <boundSeconds> <seed>
    {
        var p=Vrptw.ParseSolomon(args[1]);double secs=double.Parse(args[2],inv),bsecs=double.Parse(args[3],inv);int seed=int.Parse(args[4],inv);
        var a=VrptwAlns.Solve(p,TimeSpan.FromSeconds(secs),seed);var va=a.Routes is null?null:VrptwVerifier.Check(p,a.Routes,a.Distance);
        if(va is {Valid:false})invalid++;
        var sw=System.Diagnostics.Stopwatch.StartNew();
        var r=VrptwBound.Solve(p,a.Routes?.Select(x=>(IReadOnlyList<int>)x)??[],TimeSpan.FromSeconds(bsecs));var boundSecs=sw.Elapsed.TotalSeconds;
        VrptwBoundChecker.Verdict? chk=null;double checkSecs=0;
        if(r.Cert is {} c){sw.Restart();chk=VrptwBoundChecker.Check(p,c,TimeSpan.FromSeconds(Math.Max(60,bsecs)));checkSecs=sw.Elapsed.TotalSeconds;}
        long? lb=chk is {Valid:true}?r.Cert!.BoundCeil:null;
        var o=Outcome.Classify("vrptw",p.Name,"alns+ng-route-CG-bound",va is not null,va?.Valid==true,va?.Distance??0,lb,secs+boundSecs,a.SecondsToFirst,a.SecondsToBest,chk?.Detail??r.Stop);
        Solomon.Reference.TryGetValue(p.Name,out var reference);
        Emit(new{o,reference,referenceRespectsBound=lb is null||reference==0||reference>=lb,lpValue=r.LpValue,columns=r.Columns,iterations=r.Iterations,boundSeconds=boundSecs,
            checkSeconds=checkSecs,stop=r.Stop,claimedMinRc=r.Cert?.MinReducedCostScaled,checkerMinRc=chk?.RecomputedMinRc,checkerValid=chk?.Valid,trace=r.Trace.Select(x=>new[]{x.T,(double)x.Lb}),seed});
        break;
    }
    case "jobshop":   // jobshop <seconds> <seed>: Taillard ta01-ta10 (15x15), dispatch rule vs CP-SAT (1 worker), equal wall budget
    {
        double secs=double.Parse(args[1],inv);int seed=int.Parse(args[2],inv);
        (string N,long Ts,long Ms,long Opt)[] ta=[("ta01",840612802,398197754,1231),("ta02",1314640371,386720536,1244),("ta03",1227221349,316176388,1218),
            ("ta04",342269428,1806358582,1175),("ta05",1603221416,1501949241,1224),("ta06",1357584978,1734077082,1238),("ta07",44531661,1374316395,1227),
            ("ta08",302545136,2092186050,1217),("ta09",1153780144,1393392374,1274),("ta10",73896786,1544979948,1241)];
        foreach(var (n,ts,ms,opt) in ta)
        {
            var js=JobShop.Taillard(n,15,15,ts,ms);var lb=JobShopVerifier.LowerBound(js);
            var d=JobShopSolvers.Dispatch(js);var vd=JobShopVerifier.Check(js,d.Start!,d.Makespan);if(!vd.Valid)invalid++;
            Emit(new{o=Outcome.Classify("jobshop",n,"dispatch (MWKR, Giffler-Thompson)",true,vd.Valid,vd.Makespan,lb,d.Seconds,null,null,vd.Detail),publishedOptimum=opt,belowPublishedOptimum=vd.Makespan<opt,seed});
            var c=JobShopSolvers.CpSat(js,secs,1,seed);var vc=c.Start is null?null:JobShopVerifier.Check(js,c.Start,c.Makespan);if(vc is {Valid:false})invalid++;
            Emit(new{o=Outcome.Classify("jobshop",n,"cp-sat(1 worker)",c.Start is not null,vc?.Valid==true,vc?.Makespan??0,lb,c.Seconds,null,null,vc?.Detail??c.Status),
                engineStatus=c.Status,engineBound=c.EngineBound,publishedOptimum=opt,belowPublishedOptimum=vc is not null&&vc.Makespan<opt,seed});
        }
        break;
    }
    case "fjsp":   // fjsp <dir with mk01..mk10.txt> <seconds>: Brandimarte FJSP, dispatch rule vs CP-SAT (warm-started by the rule, 1 worker), equal budget
    {
        // best known makespans (literature, upper bounds; Mk01, Mk02, Mk08, Mk09 proven optimal): reference only, never a proof
        var bkv=new Dictionary<string,int>{["mk01"]=40,["mk02"]=26,["mk03"]=204,["mk04"]=60,["mk05"]=172,["mk06"]=57,["mk07"]=139,["mk08"]=523,["mk09"]=307,["mk10"]=189};
        var secs=double.Parse(args[2],inv);
        foreach(var file in Directory.GetFiles(args[1],"mk*.txt").OrderBy(x=>x,StringComparer.Ordinal))
        {
            var name=Path.GetFileNameWithoutExtension(file);var f=Fjsp.Parse(name,File.ReadAllText(file),zeroBased:true);
            var d=FjspSolvers.Dispatch(f);var dv=FjspVerifier.Check(f,d.Schedule!);
            var c=FjspSolvers.CpSat(f,Math.Max(0.1,secs-d.Seconds),1,hint:d.Schedule);var cv=c.Schedule is null?null:FjspVerifier.Check(f,c.Schedule);
            var lb=FjspVerifier.LowerBound(f);
            Console.WriteLine(JsonSerializer.Serialize(new{instance=name,jobs=f.Jobs,machines=f.Machines,ops=f.Ops.Sum(o=>o.Length),seconds=secs,
                rule=dv.Valid?dv.Makespan:(long?)null,cpsat=cv is {Valid:true}?cv.Makespan:(long?)null,cpsatStatus=c.Status,cpsatBoundClaim=c.EngineBound,
                independentLowerBound=lb,bestKnown=bkv.GetValueOrDefault(name),gapToBestKnownPct=cv is {Valid:true}&&bkv.ContainsKey(name)?Math.Round(100.0*(cv.Makespan-bkv[name])/bkv[name],2):(double?)null,
                verified=dv.Valid&&cv is {Valid:true}}));
        }
        break;
    }
    case "roster":   // roster <employees> <days> <seconds> <seed>: CP-SAT (1 worker) vs greedy, equal wall budget
    {
        var r=Roster.Generate($"roster-{args[1]}x{args[2]}-s{args[4]}",int.Parse(args[1],inv),int.Parse(args[2],inv),int.Parse(args[4],inv));double secs=double.Parse(args[3],inv);
        var lp=RosterBound.Certify(r);var lb=Math.Max(RosterVerifier.LowerBound(r),lp.Bound??long.MinValue);
        Console.Error.WriteLine($"LP bound {lp.Bound} (lp {lp.LpValue:F1}, {lp.Seconds:F2}s, {lp.Detail}); simple bound {RosterVerifier.LowerBound(r)}");
        var g=RosterSolvers.Greedy(r);var vg=RosterVerifier.Check(r,g.Assign!);if(!vg.Valid)invalid++;
        Emit(new{o=Outcome.Classify("roster",r.Name,"greedy",true,vg.Valid,vg.Cost,lb,g.Seconds,null,null,vg.Detail),shortage=vg.Shortage});
        var c=RosterSolvers.CpSat(r,secs,1);var vc=c.Assign is null?null:RosterVerifier.Check(r,c.Assign,c.Cost);if(vc is {Valid:false})invalid++;
        Emit(new{o=Outcome.Classify("roster",r.Name,"cp-sat(1 worker)",c.Assign is not null,vc?.Valid==true,vc?.Cost??0,lb,c.Seconds,null,null,vc?.Detail??c.Status),shortage=vc?.Shortage,engineStatus=c.Status,engineBound=c.EngineBound});
        break;
    }
    case "selector-plant":   // selector-plant <plantselect.jsonl>: train sizes 10/20, test unseen size 40; feature = budget
    {
        var rows=File.ReadLines(args[1]).Select(l=>JsonDocument.Parse(l).RootElement).ToList();
        string[] strategies=["rule","mip","cutsMip","portfolio"];
        long? V(JsonElement e,string k)=>e.TryGetProperty(k,out var x)&&x.ValueKind==JsonValueKind.Number?(long)x.GetDouble():null;
        var train=rows.Where(r=>r.GetProperty("products").GetInt32()!=40).ToList();var test=rows.Where(r=>r.GetProperty("products").GetInt32()==40).ToList();
        // a strategy with no verified plan is scored with the departmental rule plan's objective + |rule| (a clear loss)
        long Obj(JsonElement r,string s){var rule=V(r,"rule")!.Value;return V(r,s)??rule+Math.Abs(rule);}
        var sel=new Selector{MinObservations=3};
        sel.Train(train.SelectMany(r=>strategies.Select(s=>new Selector.Observation("factory","b"+r.GetProperty("budget").GetDouble(),r.GetProperty("scenario").GetString()+r.GetProperty("products").GetInt32(),s,r.GetProperty("seed").GetInt32(),Obj(r,s)))));
        // single best on train (by mean regret)
        double Reg(JsonElement r,string s){var best=strategies.Min(x=>Obj(r,x));return (Obj(r,s)-best)/(double)Math.Max(1,Math.Abs(best));}
        var sbs=strategies.OrderBy(s=>train.Average(r=>Reg(r,s))).First();
        var sw=System.Diagnostics.Stopwatch.StartNew();var picks=test.Select(r=>sel.Decide(new ProblemFeatures("factory","b"+r.GetProperty("budget").GetDouble(),0,0,0,1,false,r.GetProperty("budget").GetDouble(),1,RequiredEvidence.ExactFeasible)).Steps[0].Strategy).ToList();
        var decideMicros=sw.Elapsed.TotalMicroseconds/test.Count;
        Emit(new{trainCases=train.Count,testCases=test.Count,testSize=40,singleBestOnTrain=sbs,decisionMicrosecondsPerCase=decideMicros,
            selectorMeanRegretPercent=100*test.Select((r,i)=>Reg(r,picks[i])).Average(),
            perStrategyMeanRegretPercent=strategies.ToDictionary(s=>s,s=>100*test.Average(r=>Reg(r,s))),
            picksByBudget=test.Select((r,i)=>(b:r.GetProperty("budget").GetDouble(),p:picks[i])).GroupBy(x=>x.b).ToDictionary(g=>g.Key.ToString(inv),g=>g.Select(x=>x.p).Distinct().ToArray())});
        break;
    }
    case "selector-eval":   // selector-eval <jsonl>...
        Emit(SelectorEval.Run(args[1..],inst=>Taillard.All.FirstOrDefault(t=>t.Name==inst)?.Class??"?"));break;
    default: Console.Error.WriteLine("modes: taillard-validate | flowshop <name|class|all> <s> <seed> | solomon <file> <s> <seed> [customers]");return 2;
}
if(invalid>0)Console.Error.WriteLine($"{invalid} result(s) rejected by the exact verifier");
return invalid>0?1:0;

int Hybrid(FlowShop f,Taillard t,double secs,int seed,long lb)
{
    // EQUAL budget: IG gets secs/2, CP-SAT warm-started from IG's permutation gets the remaining secs/2
    var sw=System.Diagnostics.Stopwatch.StartNew();
    var ig=FlowShopSearch.IteratedGreedy(f,TimeSpan.FromSeconds(secs/2),seed);
    var hy=FlowShopCpSat.Solve(f,Math.Max(0.1,secs-sw.Elapsed.TotalSeconds),1,ig.Permutation,seed);
    var total=sw.Elapsed.TotalSeconds;
    var o=Score(f,t,hy with{Seconds=total},"hybrid IG/2+CP-SAT/2",lb);
    // the hybrid's answer is the better of the two verified results (IG's permutation is always available)
    var vi=FlowShopVerifier.Check(f,ig.Permutation,ig.Makespan);
    if(vi.Valid&&(o.Objective is null||vi.Makespan<o.Objective))o=Outcome.Classify("flowshop",t.Name,"hybrid IG/2+CP-SAT/2",true,true,vi.Makespan,lb,total,null,ig.SecondsToBest,"ig");
    Emit(new{o,t.Bks,engineStatus=hy.Status,engineBound=hy.EngineBound,igHalf=ig.Makespan,seed});
    return o.Evidence==Evidence.Invalid?1:0;
}

static FlowShop Inst(string name)
{
    if(name.StartsWith("rand-",StringComparison.Ordinal)){var d=name[5..].Split('x');return FlowShop.Random(name,int.Parse(d[0],System.Globalization.CultureInfo.InvariantCulture),int.Parse(d[1],System.Globalization.CultureInfo.InvariantCulture),7);}
    return Taillard.All.Single(t=>t.Name==name).Instance();
}

static Outcome Score(FlowShop f,Taillard t,FlowShopCpSat.Result r,string name,long lb)
{
    if(r.Permutation is null)return Outcome.Classify("flowshop",t.Name,name,false,false,0,lb,r.Seconds,r.SecondsToFirst,null,r.Status);
    var v=FlowShopVerifier.Check(f,r.Permutation);
    // the CP-SAT objective is a claim: the permutation re-evaluates to a semi-active schedule whose makespan can only be <= it
    var detail=v.Makespan<=r.Makespan?v.Detail:$"re-evaluated {v.Makespan} > engine {r.Makespan}";
    return Outcome.Classify("flowshop",t.Name,name,true,v.Valid&&v.Makespan<=r.Makespan,v.Makespan,lb,r.Seconds,r.SecondsToFirst,null,detail);
}

/// <summary>Taillard (1993) instances: time seed, published lower bound, best known upper bound (optimal where proven).</summary>
sealed record Taillard(string Name,string Class,int Jobs,int Machines,long Seed,long PublishedLb,long Bks)
{
    public FlowShop Instance()=>FlowShop.Taillard(Name,Jobs,Machines,Seed);
    private static IEnumerable<Taillard> Class_(string cls,int n,int m,int first,long[] seeds,long[] lb,long[] ub)=>
        seeds.Select((s,k)=>new Taillard($"ta{first+k:000}",cls,n,m,s,lb[k],ub[k]));
    public static readonly Taillard[] All=
    [
        ..Class_("20x5",20,5,1,[873654221,379008056,1866992158,216771124,495070989,402959317,1369363414,2021925980,573109518,88325120],
            [1232,1290,1073,1268,1198,1180,1226,1170,1206,1082],[1278,1359,1081,1293,1235,1195,1234,1206,1230,1108]),
        ..Class_("20x10",20,10,11,[587595453,1401007982,873136276,268827376,1634173168,691823909,73807235,1273398721,2065119309,1672900551],
            [1448,1479,1407,1308,1325,1290,1388,1363,1472,1356],[1582,1659,1496,1377,1419,1397,1484,1538,1593,1591]),
        ..Class_("20x20",20,20,21,[479340445,268827376,1958948863,918272953,555010963,2010851491,1519833303,1748670931,1923497586,1829909967],
            [1911,1711,1844,1810,1899,1875,1875,1880,1840,1900],[2297,2099,2326,2223,2291,2226,2273,2200,2237,2178]),
        ..Class_("50x5",50,5,31,[1328042058,200382020,496319842,1203030903,1730708564,450926852,1303135678,1273398721,587288402,248421594],
            [2712,2808,2596,2740,2837,2793,2689,2667,2527,2776],[2724,2834,2621,2751,2863,2829,2725,2683,2552,2782]),
        ..Class_("50x10",50,10,41,[1958948863,575633267,655816003,1977864101,93805469,1803345551,49612559,1899802599,2013025619,578962478],
            [2907,2821,2801,2968,2908,2941,3062,2959,2795,3046],[2991,2867,2839,3063,2976,3006,3093,3037,2897,3065]),
    ];
}

/// <summary>Published optimal total distances for the 1-decimal truncated convention (minimum distance, no vehicle
/// minimisation), as x10 integers. Used only as reference values to report a gap; never as proof.</summary>
static class Solomon
{
    public static readonly Dictionary<string,long> Reference=new()
    {
        ["R101"]=16377,["R102"]=14666,["R103"]=12087,["R104"]=9715,["R105"]=13553,["R106"]=12346,["R107"]=10646,["R108"]=9321,
        ["R109"]=11469,["R110"]=10680,["R111"]=10487,["R112"]=9486,
        ["C101"]=8273,["C102"]=8273,["C103"]=8263,["C104"]=8229,["C105"]=8273,["C106"]=8273,["C107"]=8273,["C108"]=8273,["C109"]=8273,
        ["RC101"]=16198,["RC102"]=14574,["RC103"]=12580,["RC104"]=11323,["RC105"]=15137,["RC106"]=13727,["RC107"]=12078,["RC108"]=11142,
    };
}
