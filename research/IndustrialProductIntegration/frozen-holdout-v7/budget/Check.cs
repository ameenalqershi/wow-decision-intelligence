using System.Numerics;
using System.Text.Json.Nodes;
int Compare(string a,string b)
{
 (BigInteger n,BigInteger d) Parse(string s)
 {
  var p=s.Split('/');return(BigInteger.Parse(p[0]),p.Length==2?BigInteger.Parse(p[1]):BigInteger.One);
 }
 var x=Parse(a);var y=Parse(b);
 if(x.d<=0||y.d<=0)throw new FormatException();
 return (x.n*y.d).CompareTo(y.n*x.d);
}
var v=JsonNode.Parse(File.ReadAllText(args[0]))!["payload"]!["fields"]!;
string status=v["status"]!.ToString();
var detail=JsonNode.Parse(v["details"]!.ToString())!;
string obj=detail["objective"]?.ToString()??"";
string bound=detail["lowerBound"]?.ToString()??"";
string optimum=args[1];
bool pass=status switch
{
 "ProvenOptimal"=>Compare(obj,optimum)==0&&Compare(bound,optimum)==0,
 "CertifiedGap"=>Compare(obj,optimum)>=0&&Compare(bound,optimum)<=0&&Compare(bound,obj)<=0,
 "VerifiedFeasible"=>Compare(obj,optimum)>=0&&bound=="",
 _=>false
};
Console.WriteLine(pass?"pass":"fail");
Environment.ExitCode=pass?0:1;
