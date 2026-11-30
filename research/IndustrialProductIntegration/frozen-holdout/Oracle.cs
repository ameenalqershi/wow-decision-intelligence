using System.Globalization;
using System.Text.Json;
CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
using var doc=JsonDocument.Parse(File.ReadAllText(args[0]));
var model=doc.RootElement;
var orders=model.GetProperty("orders").EnumerateArray().ToArray();
var lots=model.GetProperty("lots").EnumerateArray().ToArray();
var activities=model.GetProperty("planning").GetProperty("activities").EnumerateArray().ToArray();
int Number(JsonElement e,string p)=>int.Parse(e.GetProperty(p).GetString()!,CultureInfo.InvariantCulture);
var capacity=activities.Select(a=>Number(a,"maximum")).ToArray();
var expiry=lots.Select(l=>DateOnly.Parse(l.GetProperty("expiresOn").GetString()!).DayNumber).ToArray();
var price=activities.Select(a=>Number(a.GetProperty("costs"),"raw")).ToArray();
int? optimum=null;
// Enumerate all integer flows independently of the engine. For the frozen
// bipartite capacitated transportation family, an integral LP optimum exists.
void Search(int order,int lot,int remaining,int score)
{
    if(order==orders.Length){optimum=optimum is null?score:Math.Min(optimum.Value,score);return;}
    if(lot==lots.Length)
    {
        if(remaining==0)Search(order+1,0,order+1==orders.Length?0:Number(orders[order+1],"quantity"),score);
        return;
    }
    var row=orders[order];
    bool eligible=row.GetProperty("eligibleLots").EnumerateArray().Any(x=>x.GetString()==lots[lot].GetProperty("id").GetString());
    int day=DateOnly.Parse(row.GetProperty("day").GetString()!).DayNumber;
    int coefficient=args[1]=="min-cost"?price[lot]:Number(row,"fefoPriority")*(expiry[lot]-day);
    for(int x=0;x<=(eligible?Math.Min(remaining,capacity[lot]):0);x++)
    {
        capacity[lot]-=x;
        Search(order,lot+1,remaining-x,score+x*coefficient);
        capacity[lot]+=x;
    }
}
Search(0,0,Number(orders[0],"quantity"),0);
Console.WriteLine(optimum is null?"ProvenInfeasible":$"ProvenOptimal {optimum}");
