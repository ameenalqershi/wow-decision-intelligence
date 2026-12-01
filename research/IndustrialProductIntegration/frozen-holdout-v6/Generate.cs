#:property PublishAot=false
#:property JsonSerializerIsReflectionEnabledByDefault=true
using System.Text.Json;
using System.Security.Cryptography;
using System.Globalization;
CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
string output=args[0];Directory.CreateDirectory(output);
if(File.Exists(Path.Combine(output,"manifest.json")))throw new IOException("Already frozen");
var manifest=new List<object>();var opts=new JsonSerializerOptions{WriteIndented=true};
foreach(var split in new[]{"calibration","evaluation"})
foreach(var (family,offset) in new[]{("mixed",100),("integer",200),("three-groups",300),("parity-infeasible",400)})
for(int k=0;k<(split=="calibration"?1:2);k++)
{
 int seed=(split=="calibration"?61000:96000)+offset+k;
 var rng=new Random(seed);int n=family=="three-groups"?3:2;
 string id=$"{split}-{family}-{k}",day="2026-12-01";
 var orders=new List<object>();var activities=new List<object>();int floorSum=0;
 for(int i=0;i<n;i++)
 {
  string item="p"+i;int q=2*rng.Next(1,3)+1;floorSum+=q/2;
  int each=rng.Next(5,12),pack=rng.Next(1,each);
  orders.Add(new{id="o"+i,item,unit="ea",day,quantity=q.ToString()});
  activities.Add(new{id="pack"+i,kind="purchase",day,maximum=q.ToString(),integer=true,flows=new[]{new{item,unit="ea",day,amount="2"}},costs=new{raw=pack.ToString()},uses=new[]{new{resource="shared",unit="slot",day,amount="1"}}});
  if(family!="parity-infeasible"||i!=0)
   activities.Add(new{id="each"+i,kind="purchase",day,maximum=q.ToString(),integer=family=="integer",flows=new[]{new{item,unit="ea",day,amount="1"}},costs=new{raw=each.ToString()}});
 }
 // For parity-infeasible, ensure relaxation feasible despite the odd forced pack demand.
 decimal cap=family=="parity-infeasible"?floorSum+1m:floorSum-0.5m;
 var model=new{schema="wowdi.industrial-planning/1",tenantId="demo",modelId=id,revisionId="r1",currency="USD",orders,planning=new{activities,capacities=new[]{new{resource="shared",unit="slot",day,limit=cap.ToString()}}}};
 string file=id+".json";string path=Path.Combine(output,file);
 File.WriteAllText(path,JsonSerializer.Serialize(model,opts)+"\n");
 manifest.Add(new{id,split,family,seed,file,sha256=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant()});
}
File.WriteAllText(Path.Combine(output,"manifest.json"),JsonSerializer.Serialize(manifest,opts)+"\n");
