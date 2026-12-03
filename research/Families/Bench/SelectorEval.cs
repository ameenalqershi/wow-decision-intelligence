using System.Text.Json;
using WowDi.Research.Families;

/// <summary>Held-out evaluation of the selector on verified results. Train and test are disjoint instance GROUPS
/// (unseen shapes / Solomon classes), not random splits of the same group. Regret is measured against the
/// virtual best (best verified objective among the strategies run on that instance and seed).</summary>
static class SelectorEval
{
    static readonly HashSet<string> FlowTrain=["20x5","20x10","50x5"];
    static readonly HashSet<string> VrpTrain=["C1","R1"];
    public static string Group(string family,string instance)=>family=="vrptw"
        ?new string(instance.TakeWhile(char.IsLetter).ToArray())+instance.SkipWhile(char.IsLetter).First()
        :instance;

    public static object Run(string[] files,Func<string,string> shapeOf)
    {
        var obs=new List<Selector.Observation>();
        foreach(var f in files.Where(File.Exists))foreach(var line in File.ReadLines(f))
        {
            using var doc=JsonDocument.Parse(line);var o=doc.RootElement.GetProperty("o");
            if(o.GetProperty("Evidence").GetInt32() is not (3 or 4 or 5))continue;     // verified results only
            var fam=o.GetProperty("Family").GetString()!;var inst=o.GetProperty("Instance").GetString()!;
            obs.Add(new(fam,fam=="vrptw"?Group(fam,inst):shapeOf(inst),inst,o.GetProperty("Strategy").GetString()!,
                doc.RootElement.GetProperty("seed").GetInt32(),o.GetProperty("Objective").GetInt64()));
        }
        bool IsTrain(Selector.Observation o)=>o.Family=="vrptw"?VrpTrain.Contains(o.Shape):FlowTrain.Contains(o.Shape);
        var train=obs.Where(IsTrain).ToList();var test=obs.Where(o=>!IsTrain(o)).ToList();
        var sel=new Selector();sel.Train(train);
        var report=new List<object>();
        foreach(var fam in test.Select(o=>o.Family).Distinct())
        {
            var strategies=obs.Where(o=>o.Family==fam).Select(o=>o.Strategy).Distinct().OrderBy(s=>s,StringComparer.Ordinal).ToList();
            // single best solver on TRAIN (lowest mean regret)
            string Sbs()=>strategies.OrderBy(s=>Regrets(train.Where(o=>o.Family==fam),s).DefaultIfEmpty(double.MaxValue).Average()).First();
            var sbs=Sbs();
            var cases=test.Where(o=>o.Family==fam).GroupBy(o=>(o.Instance,o.Seed)).ToList();
            double selR=0,sbsR=0;int selBest=0,n=0;var single=strategies.ToDictionary(s=>s,_=>0.0);var picks=new Dictionary<string,int>();
            foreach(var c in cases)
            {
                var best=c.Min(o=>o.VerifiedObjective);
                var feats=new ProblemFeatures(fam,c.First().Shape,0,0,0,1,false,10,1,RequiredEvidence.ExactFeasible);
                var plan=sel.Decide(feats);var pick=plan.Steps.First().Strategy;picks[pick]=picks.GetValueOrDefault(pick)+1;
                double R(string s){var x=c.FirstOrDefault(o=>o.Strategy==s);return x is null?double.NaN:(x.VerifiedObjective-best)/(double)best;}
                var r=R(pick);if(double.IsNaN(r))continue;n++;selR+=r;if(r==0)selBest++;sbsR+=R(sbs);
                foreach(var s in strategies)single[s]+=double.IsNaN(R(s))?0:R(s);
            }
            report.Add(new{family=fam,trainCases=train.Count(o=>o.Family==fam),testCases=n,
                testGroups=cases.Select(c=>c.First().Shape).Distinct().OrderBy(x=>x).ToArray(),
                selectorMeanRegretPercent=100*selR/Math.Max(1,n),selectorHitsVirtualBest=selBest,selectorPicks=picks,
                singleBestOnTrain=sbs,singleBestMeanRegretPercent=100*sbsR/Math.Max(1,n),
                perStrategyMeanRegretPercent=single.ToDictionary(kv=>kv.Key,kv=>100*kv.Value/Math.Max(1,n))});
        }
        return report;
    }

    static IEnumerable<double> Regrets(IEnumerable<Selector.Observation> obs,string s)=>
        obs.GroupBy(o=>(o.Instance,o.Seed)).Select(g=>{var b=g.Min(o=>o.VerifiedObjective);var x=g.FirstOrDefault(o=>o.Strategy==s);return x is null?double.NaN:(x.VerifiedObjective-b)/(double)b;}).Where(v=>!double.IsNaN(v));
}
