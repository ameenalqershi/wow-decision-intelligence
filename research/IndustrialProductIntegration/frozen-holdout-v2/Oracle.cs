using System.Text.Json.Nodes;
using System.Globalization;
CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
var m=JsonNode.Parse(File.ReadAllText(args[0]))!;
string family=args[1];
int N(JsonNode? n)=>int.Parse(n!.ToString(),CultureInfo.InvariantCulture);
string Rational(long n,long d)
{
 long a=Math.Abs(n),b=d;while(b!=0){long r=a%b;a=b;b=r;}return d/a==1?(n/a).ToString():$"{n/a}/{d/a}";
}
if(family=="schedule")
{
 int totalLate=0,totalCash=0;
 var jobs=m["jobs"]!.AsArray();
 for(int i=0;i<jobs.Count;i+=2)
 {
  var a=jobs[i]!;var b=jobs[i+1]!;int? best=null;
  int horizon=N(m["horizonSeconds"]);
  for(int x=N(a["release"]);x<horizon;x++)
  for(int y=N(b["release"]);y<horizon;y++)
  {
   if(x+1>y||x+1>N(a["deadline"])||y+1>N(b["deadline"]))continue;
   int late=Math.Max(0,x+1-N(a["due"]))+Math.Max(0,y+1-N(b["due"]));
   best=best is null?late:Math.Min(best.Value,late);
  }
  if(best is null){Console.WriteLine("ProvenInfeasible");return;}
  totalLate+=best.Value;totalCash+=N(a["alternatives"]![0]!["cost"])+N(b["alternatives"]![0]!["cost"]);
 }
 Console.WriteLine($"ProvenOptimal [{totalLate},{totalCash}]");return;
}
if(family=="policy")
{
 var scenarios=m["scenarios"]!.AsArray();
 int best=int.MaxValue;
 for(int mask=0;mask<4;mask++)
 {
  int expectedNumerator=0;
  foreach(var s in scenarios)
  {
   var model=s!["model"]!;var acts=model["planning"]!["planning"]!["activities"]!.AsArray();var jobs=model["scheduling"]!["jobs"]!.AsArray();
   int cost=N(jobs[2]!["alternatives"]![0]!["cost"]),remaining=2;
   for(int bit=0;bit<2;bit++)if((mask&(1<<bit))!=0)
   {
    cost+=N(acts[0]!["costs"]!["raw"])+N(acts[bit+1]!["costs"]!["production"])+N(jobs[bit]!["alternatives"]![0]!["cost"]);remaining--;
   }
   cost+=remaining*N(acts[3]!["costs"]!["procurement"]);
   expectedNumerator+=(s["id"]!.ToString()=="common"?9:1)*cost;
  }
  best=Math.Min(best,expectedNumerator);
 }
 Console.WriteLine("ProvenOptimal "+Rational(best,10));return;
}
var orders=m["orders"]!.AsArray();var planning=m["planning"]!;var activities=planning["activities"]!.AsArray();
if(family=="memory")
{
 int capacity=N(planning["capacities"]![0]!["limit"]),best=int.MaxValue;
 for(int mask=0;mask<(1<<orders.Count);mask++)
 {
  int cost=0,usage=0;
  for(int j=0;j<orders.Count;j++)
  {
   var fast=activities[2*j]!;var slow=activities[2*j+1]!;
   if((mask&(1<<j))!=0){cost+=N(fast["costs"]!["raw"]);usage+=N(fast["uses"]![0]!["amount"]);}
   else cost+=N(slow["costs"]!["raw"]);
  }
  if(usage<=capacity)best=Math.Min(best,cost);
 }
 Console.WriteLine("ProvenOptimal "+best);return;
}
long twiceCost=0;
for(int j=0;j<orders.Count;j++)
{
 int q=N(orders[j]!["quantity"]),pack=N(activities[2*j]!["costs"]!["raw"]),each=N(activities[2*j+1]!["costs"]!["raw"]);
 if(family=="lp")twiceCost+=Math.Min(q*pack,2*q*each);
 else
 {
  int best=int.MaxValue;
  for(int k=0;k<=q/2;k++)best=Math.Min(best,k*pack+(q-2*k)*each);
  twiceCost+=2*best;
 }
}
Console.WriteLine("ProvenOptimal "+Rational(twiceCost,2));
