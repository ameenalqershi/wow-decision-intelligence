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
int[,] dp=new int[capA+1,capB+1];
for(int i=0;i<n;i++)
 for(int aa=capA;aa>=a[i];aa--)
  for(int bb=capB;bb>=b[i];bb--)
   dp[aa,bb]=Math.Max(dp[aa,bb],dp[aa-a[i],bb-b[i]]+saving[i]);
Console.WriteLine(baseCost-dp[capA,capB]);
