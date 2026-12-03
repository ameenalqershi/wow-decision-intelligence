using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using WowDi.Research.Engine;
using WowDi.Research.Engine.General;
using WowDi.Research.Engine.Tests;
using WowDi.Research.Sparse;

// usage: million <solvedCases> <validationCases> <seed> <out.json>
// Counts DISTINCT cases only (SHA-256 of the canonical spec JSON); a duplicate is generated again, never counted twice.
int solved=int.Parse(args[0]),validation=int.Parse(args[1]),seed=int.Parse(args[2]);var outPath=args[3];
var seen=new HashSet<string>(StringComparer.Ordinal);var rnd=new Random(seed);
string H(ModelSpec s)=>Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(s,Json.Options))));
var c=new Dictionary<string,long>{["environmentsSolvedAgainstReference"]=0,["provenOptimalMatchingReference"]=0,["provenInfeasibleMatchingReference"]=0,
    ["wrong"]=0,["abstained"]=0,["duplicatesSkipped"]=0,["corruptedRejected"]=0,["corruptedFalseAccept"]=0,["validationDuplicatesSkipped"]=0};
var perKind=new Dictionary<string,long>();var sw=System.Diagnostics.Stopwatch.StartNew();
for(long i=0;i<solved;)
{
    var env=GeneralEngineTests.Generators[(int)(i%GeneralEngineTests.Generators.Length)](rnd);
    if(!seen.Add(H(env.Spec))){c["duplicatesSkipped"]++;if(c["duplicatesSkipped"]>10L*solved)break;continue;}
    i++;var r=GeneralEngine.Solve(env.Spec,5);c["environmentsSolvedAgainstReference"]++;perKind[env.Kind]=perKind.GetValueOrDefault(env.Kind)+1;
    var want=env.Exact??(env.Optimum is {} o?Q.Of(o):(Q?)null);
    if(want is null){if(r.Verdict=="Infeasible")c["provenInfeasibleMatchingReference"]++;else if(r.Verdict is "Optimal" or "Verified")c["wrong"]++;else c["abstained"]++;}
    else if(r.Verdict=="Optimal"&&r.ObjectiveExact==want+" SAR")c["provenOptimalMatchingReference"]++;
    else if(r.Verdict is "Optimal" or "Verified")c["wrong"]++;else c["abstained"]++;
    if(i%10000==0)Console.Error.WriteLine($"solved {i} in {sw.Elapsed.TotalSeconds:F0}s");
}
var seenBad=new HashSet<string>(StringComparer.Ordinal);
for(long i=0;i<validation;)
{
    var env=GeneralEngineTests.Generators[(int)(i%GeneralEngineTests.Generators.Length)](rnd);
    var (kind,bad)=GeneralEngineTests.Corrupt(env,rnd);
    if(!seenBad.Add(H(bad))){c["validationDuplicatesSkipped"]++;if(c["validationDuplicatesSkipped"]>10L*validation)break;continue;}
    i++;var (cm,errs)=GeneralCompiler.Compile(bad);   // validation layers only: nothing is solved for a corrupted input
    if(cm is null&&errs.Count>0)c["corruptedRejected"]++;else c["corruptedFalseAccept"]++;
    perKind["corrupt:"+kind]=perKind.GetValueOrDefault("corrupt:"+kind)+1;
    if(i%100000==0)Console.Error.WriteLine($"validated {i} in {sw.Elapsed.TotalSeconds:F0}s");
}
File.WriteAllText(outPath,JsonSerializer.Serialize(new{seed,counts=c,perKind,seconds=sw.Elapsed.TotalSeconds,
    rule="distinct specs only (SHA-256 of canonical JSON); references are exhaustive search or exact vertex enumeration written from generator arrays"},new JsonSerializerOptions{WriteIndented=true}));
Console.WriteLine(File.ReadAllText(outPath));
