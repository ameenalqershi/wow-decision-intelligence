#:property PublishAot=false
#:property JsonSerializerIsReflectionEnabledByDefault=true
using System.Globalization;
using System.Text.Json;
using System.Security.Cryptography;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var output = args[0];
Directory.CreateDirectory(output);
var manifest = Path.Combine(output,"cases.json");
if (File.Exists(manifest)) throw new IOException("Already frozen");
var options = new JsonSerializerOptions { WriteIndented = true };
var cases = new List<object>();
foreach (var split in new[] {"calibration","evaluation"})
foreach (var (family,number) in new[] {("cost",100),("expiry",200),("shortage",300)})
for (int i=0;i<(split=="calibration"?2:4);i++)
{
    int seed=(split=="calibration"?10000:90000)+number+i;
    var random=new Random(seed);
    int[] demand=Enumerable.Range(0,3).Select(_=>random.Next(1,5)).ToArray();
    int[] capacity=Enumerable.Range(0,3).Select(_=>random.Next(2,7)).ToArray();
    if(family=="shortage")capacity=[1,0,0];else capacity[2]+=demand.Sum();
    int[] expiry=Enumerable.Range(0,3).Select(_=>random.Next(0,12)).ToArray();
    int[] cost=Enumerable.Range(0,3).Select(_=>random.Next(1,10)).ToArray();
    int[] priority=Enumerable.Range(0,3).Select(_=>random.Next(1,4)).ToArray();
    int[][] eligible=Enumerable.Range(0,3).Select(_=>Enumerable.Range(0,3).Where(j=>j==2||random.Next(2)==1).ToArray()).ToArray();
    string id=$"{split}-{family}-{i}",day="2026-12-01";
    var study=new {
        schema="wowdi.industrial-planning/1",tenantId="holdout",modelId=id,revisionId="r1",currency="USD",traceLots=true,
        orders=Enumerable.Range(0,3).Select(o=>new {id="O"+o,item="part",unit="ea",day,quantity=demand[o].ToString(),eligibleLots=eligible[o].Select(j=>"L"+j).ToArray(),fefoPriority=priority[o].ToString()}).ToArray(),
        lots=Enumerable.Range(0,3).Select(j=>new {id="L"+j,item="part",unit="ea",availableFrom=day,expiresOn=new DateOnly(2026,12,1).AddDays(expiry[j]).ToString("yyyy-MM-dd"),qualityStatus="released"}).ToArray(),
        planning=new {activities=Enumerable.Range(0,3).Select(j=>new {id="buy"+j,kind="purchase",day,maximum=capacity[j].ToString(),flows=new[]{new {item="part",unit="ea",day,amount="1",lot="L"+j}},costs=new {raw=cost[j].ToString()}}).ToArray()}
    };
    string file=id+".json",path=Path.Combine(output,file);
    File.WriteAllText(path,JsonSerializer.Serialize(study,options)+"\n");
    cases.Add(new {id,split,family,seed,goal=family=="cost"?"min-cost":"min-fefo",file,sha256=Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)))});
}
File.WriteAllText(manifest,JsonSerializer.Serialize(cases,options)+"\n");
Console.WriteLine($"Generated {cases.Count} cases; no solver invoked.");
