using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
(BigInteger n,BigInteger d) Parse(string s)
{
 var p=s.Split('/');
 if(p.Length==2)return(BigInteger.Parse(p[0]),BigInteger.Parse(p[1]));
 var v=decimal.Parse(s,NumberStyles.Float,CultureInfo.InvariantCulture);var b=decimal.GetBits(v);
 BigInteger n=(uint)b[0]+((BigInteger)(uint)b[1]<<32)+((BigInteger)(uint)b[2]<<64);
 if(b[3]<0)n=-n;return(n,BigInteger.Pow(10,(b[3]>>16)&255));
}
var proof=JsonNode.Parse(File.ReadAllText(args[0]))!;
string status=proof["status"]!.ToString();
if(status!="ProvenOptimal"){Console.WriteLine("not-optimal");return 1;}
var x=Parse(proof["objective"]!.ToString());var y=Parse(proof["bound"]!.ToString());var r=Parse(args[1]);
if(x.d<=0||y.d<=0||x.n*y.d!=y.n*x.d)return 1;
bool ok=BigInteger.Abs(x.n*r.d-r.n*x.d)*10000000<=x.d*BigInteger.Max(r.d,BigInteger.Abs(r.n));
Console.WriteLine(ok?"pass":"reference-mismatch");return ok?0:1;
