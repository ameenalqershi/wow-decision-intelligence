using System.Text.Json.Nodes;
var m=JsonNode.Parse(File.ReadAllText(args[0]))!;
var orders=m["orders"]!.AsArray();var p=m["planning"]!;var acts=p["activities"]!.AsArray();
int N(JsonNode? v)=>int.Parse(v!.ToString());
int n=orders.Count,capA=N(p["capacities"]![0]!["limit"]),capB=N(p["capacities"]![1]!["limit"]);
int[] a=new int[n],b=new int[n],saving=new int[n];int baseCost=0;
for(int i=0;i<n;i++)
{
 var pack=acts.Single(x=>x!["id"]!.ToString()=="pack"+i)!;
 var each=acts.Single(x=>x!["id"]!.ToString()=="each"+i)!;
 if(N(orders[i]!["quantity"])!=3||N(pack["maximum"])!=1||N(each["maximum"])!=3||N(pack["flows"]![0]!["amount"])!=2||N(each["flows"]![0]!["amount"])!=1||pack["integer"]!.GetValue<bool>()!=true)throw new Exception("outside oracle profile");
 a[i]=N(pack["uses"]![0]!["amount"]);b[i]=N(pack["uses"]![1]!["amount"]);
 int c=N(each["costs"]!["raw"]);baseCost+=3*c;saving[i]=2*c-N(pack["costs"]!["raw"]);
}
int best=0;
for(int mask=0;mask<(1<<n);mask++)
{
 int aa=0,bb=0,v=0;
 for(int i=0;i<n;i++)if((mask&(1<<i))!=0){aa+=a[i];bb+=b[i];v+=saving[i];}
 if(aa<=capA&&bb<=capB)best=Math.Max(best,v);
}
Console.WriteLine($"ProvenOptimal {baseCost-best}");
