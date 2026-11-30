#:property PublishAot=false
#:property JsonSerializerIsReflectionEnabledByDefault=true
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.Cryptography;
using System.Globalization;
CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
var root=args[0];var dest=args[1];Directory.CreateDirectory(dest);
if(File.Exists(Path.Combine(dest,"manifest.json")))throw new IOException("Already frozen");
var manifest=new List<object>();var options=new JsonSerializerOptions{WriteIndented=true};
foreach(var split in new[]{"calibration","evaluation"})
foreach(var (family,n) in new[]{("lp",1),("mixed",2),("components",3),("schedule",4),("policy",5),("memory",6)})
for(int k=0;k<(split=="calibration"?1:2);k++)
{
 int seed=(split=="calibration"?21000:92000)+n*100+k;
 var rng=new Random(seed);string id=$"{split}-{family}-{k}",day="2026-12-01";
 JsonNode model;
 if(family=="schedule")
 {
  model=JsonNode.Parse(File.ReadAllText(Path.Combine(root,"samples/IndustrialScheduling/decomposition/small.json")))!;
  model["revisionId"]=id;
  foreach(var j in model["jobs"]!.AsArray())
  {
   j!["release"]=rng.Next(0,2);j["due"]=rng.Next(1,3);
   j["alternatives"]![0]!["cost"]=rng.Next(1,20);
  }
 }
 else if(family=="policy")
 {
  model=JsonNode.Parse(File.ReadAllText(Path.Combine(root,"samples/IndustrialJoint/policy-risk-expected.json")))!;
  foreach(var s in model["scenarios"]!.AsArray())
  {
   var p=s!["model"]!["planning"]!;p["revisionId"]=id+"-"+s["id"]!.GetValue<string>();
   s["model"]!["scheduling"]!["revisionId"]=p["revisionId"]!.GetValue<string>();
   p["planning"]!["activities"]![3]!["costs"]!["procurement"]=rng.Next(7,20).ToString();
   foreach(var j in s["model"]!["scheduling"]!["jobs"]!.AsArray())j!["alternatives"]![0]!["cost"]=rng.Next(0,25);
  }
 }
 else
 {
  int count=family=="components"?130:family=="memory"?12:3;
  var orders=new List<object>();var activities=new List<object>();
  for(int i=0;i<count;i++)
  {
   string item="p"+i;int q=family=="memory"?1:rng.Next(1,8);
   orders.Add(new{id="o"+i,item,unit="ea",day,quantity=q.ToString()});
   if(family=="memory")
   {
    activities.Add(new{id="fast"+i,kind="purchase",day,maximum="1",integer=true,flows=new[]{new{item,unit="ea",day,amount="1"}},costs=new{raw=rng.Next(1,8).ToString()},uses=new[]{new{resource="shared",unit="slot",day,amount=rng.Next(1,4).ToString()}}});
    activities.Add(new{id="slow"+i,kind="purchase",day,maximum="1",integer=true,flows=new[]{new{item,unit="ea",day,amount="1"}},costs=new{raw=rng.Next(8,20).ToString()}});
   }
   else
   {
    activities.Add(new{id="pack"+i,kind="purchase",day,maximum=q.ToString(),integer=family!="lp",flows=new[]{new{item,unit="ea",day,amount="2"}},costs=new{raw=rng.Next(1,15).ToString()}});
    activities.Add(new{id="each"+i,kind="purchase",day,maximum=q.ToString(),integer=false,flows=new[]{new{item,unit="ea",day,amount="1"}},costs=new{raw=rng.Next(1,10).ToString()}});
   }
  }
  model=JsonSerializer.SerializeToNode(new{schema="wowdi.industrial-planning/1",tenantId="demo",modelId=id,revisionId="r1",currency="USD",orders,planning=new{activities}},options)!;
  if(family=="memory")
  {
   model["planning"]!["capacities"]=JsonSerializer.SerializeToNode(new[]{new{resource="shared",unit="slot",day,limit="9"}});
   model["planning"]!["linkedCapacityProof"]=true;
  }
 }
 string file=id+".json";Save(file,model);
 string? revised=null;
 if(family=="memory")
 {
  var next=model.DeepClone();next["revisionId"]="r2";
  next["planning"]!["activities"]![1]!["costs"]!["raw"]=rng.Next(20,30).ToString();
  revised=id+".revised.json";Save(revised,next);
 }
 manifest.Add(new{id,split,family,seed,file,revised});
}
File.WriteAllText(Path.Combine(dest,"manifest.json"),JsonSerializer.Serialize(manifest,options)+"\n");
void Save(string f,JsonNode n)=>File.WriteAllText(Path.Combine(dest,f),n.ToJsonString(options)+"\n");
