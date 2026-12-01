using System.Text.Json.Nodes;
using System.Globalization;
CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
var m=JsonNode.Parse(File.ReadAllText(args[0]))!;
var orders=m["orders"]!.AsArray();var p=m["planning"]!;var acts=p["activities"]!.AsArray();
int N(JsonNode? v)=>int.Parse(v!.ToString());
int cap2=(int)(2*decimal.Parse(p["capacities"]![0]!["limit"]!.ToString()));
int? Enumerate(int step)
{
 int? best=null;
 void Search(int i,int used2,int cost2)
 {
  if(used2>cap2)return;
  if(i==orders.Count){best=best is null?cost2:Math.Min(best.Value,cost2);return;}
  int q=N(orders[i]!["quantity"]);
  var pack=acts.Single(a=>a!["id"]!.ToString()=="pack"+i)!;
  var each=acts.SingleOrDefault(a=>a!["id"]!.ToString()=="each"+i);
  for(int k2=0;k2<=q;k2+=step)
  {
   int remainder=q-k2;
   if(each is null&&remainder!=0)continue;
   int z=k2*N(pack["costs"]!["raw"])+(each is null?0:2*remainder*N(each["costs"]!["raw"]));
   Search(i+1,used2+k2,cost2+z);
  }
 }
 Search(0,0,0);return best;
}
string R(int v)=>v%2==0?(v/2).ToString():$"{v}/2";
var integer=Enumerate(2);var lp=Enumerate(1);
if(lp is null||integer is not null&&integer<=lp)throw new Exception("Expected feasible relaxation and strict gap");
Console.WriteLine(integer is null?$"ProvenInfeasible - {R(lp.Value)}":$"ProvenOptimal {R(integer.Value)} {R(lp.Value)}");
