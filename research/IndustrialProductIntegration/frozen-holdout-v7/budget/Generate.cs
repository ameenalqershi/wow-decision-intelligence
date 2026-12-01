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
foreach(var (n,offset) in new[]{(32,100),(64,200),(96,300)})
for(int k=0;k<(split=="calibration"?1:2);k++)
{
 int seed=(split=="calibration"?81000:98000)+offset+k;
 var rng=new Random(seed);string id=$"{split}-n{n}-{k}",day="2026-12-01";
 var orders=new List<object>();var activities=new List<object>();int sumA=0,sumB=0;
 for(int i=0;i<n;i++)
 {
  string item="p"+i;int q=3;int a=rng.Next(1,8),b=rng.Next(1,8);sumA+=a;sumB+=b;
  int each=rng.Next(6,16),pack=rng.Next(1,each);
  orders.Add(new{id="o"+i,item,unit="ea",day,quantity=q.ToString()});
  activities.Add(new{id="pack"+i,kind="purchase",day,maximum="1",integer=true,flows=new[]{new{item,unit="ea",day,amount="2"}},costs=new{raw=pack.ToString()},uses=new[]{new{resource="A",unit="slot",day,amount=a.ToString()},new{resource="B",unit="slot",day,amount=b.ToString()}}});
  activities.Add(new{id="each"+i,kind="purchase",day,maximum="3",integer=false,flows=new[]{new{item,unit="ea",day,amount="1"}},costs=new{raw=each.ToString()}});
 }
 var model=new{schema="wowdi.industrial-planning/1",tenantId="demo",modelId=id,revisionId="r1",currency="USD",orders,planning=new{activities,capacities=new[]{new{resource="A",unit="slot",day,limit=(sumA/2).ToString()},new{resource="B",unit="slot",day,limit=(sumB/2).ToString()}}}};
 string file=id+".json";string path=Path.Combine(output,file);
 File.WriteAllText(path,JsonSerializer.Serialize(model,opts)+"\n");
 manifest.Add(new{id,split,family="two-resource",seed,file,groups=n,sha256=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant()});
}
File.WriteAllText(Path.Combine(output,"manifest.json"),JsonSerializer.Serialize(manifest,opts)+"\n");
