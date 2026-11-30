#:property PublishAot=false
#:property JsonSerializerIsReflectionEnabledByDefault=true
using System.Text.Json;
using System.Globalization;
CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
string output=args[0];Directory.CreateDirectory(output);
if(File.Exists(Path.Combine(output,"manifest.json")))throw new IOException("Already frozen");
var cases=new List<object>();
foreach(string split in new[]{"calibration","evaluation"})
foreach(var (family,offset) in new[]{("coupled",100),("infeasible",200),("unbounded",300)})
for(int i=0;i<(split=="calibration"?1:2);i++)
{
 int seed=(split=="calibration"?31000:93000)+offset+i;
 var r=new Random(seed);string id=split+"-"+family+"-"+i;
 string mps;string expected;string? objective=null;object? witness=null;
 if(family=="coupled")
 {
  int a=r.Next(2,8),b=r.Next(2,8),x=r.Next(1,10),y=r.Next(1,10),u=r.Next(1,9),v=r.Next(1,9);
  // A=[a,1;1,b], RHS=A*(x,y)/2, c=A^T*(u,v).
  // Positive primal and row dual, equality yields exact minimum.
  int c=a*u+v,d=u+b*v;
  string Half(int n)=>(n/2m).ToString(CultureInfo.InvariantCulture);
  mps=$"NAME C\nROWS\n N OBJ\n G R1\n G R2\nCOLUMNS\n X OBJ {c} R1 {a}\n X R2 1\n Y OBJ {d} R1 1\n Y R2 {b}\nRHS\n RHS R1 {Half(a*x+y)} R2 {Half(x+b*y)}\nENDATA\n";
  int z=c*x+d*y;objective=z%2==0?(z/2).ToString():$"{z}/2";expected="ProvenOptimal";
 }
 else if(family=="infeasible")
 {
  int a=r.Next(2,8),b=r.Next(1,8),gap=r.Next(1,5);
  // Same LHS constrained above b and below b+gap; exact contradiction.
  mps=$"NAME I\nROWS\n N OBJ\n G R1\n L R2\nCOLUMNS\n X OBJ 1 R1 {a}\n X R2 {a}\n Y OBJ 1 R1 1\n Y R2 1\nRHS\n RHS R1 {b+gap} R2 {b}\nENDATA\n";
  expected="ProvenInfeasible";witness=new{kind="infeasible",dual=new{R1="1",R2="-1"}};
 }
 else
 {
  int a=r.Next(2,8),b=r.Next(1,8);
  // X-aY=0, nonnegative anchor 0 and ray (a,1) strictly improve -bX.
  mps=$"NAME U\nROWS\n N OBJ\n E R1\nCOLUMNS\n X OBJ {-b} R1 1\n Y R1 {-a}\nRHS\n RHS R1 0\nENDATA\n";
  expected="ProvenUnbounded";witness=new{kind="unbounded",primal=new{X="0",Y="0"},ray=new{X=a.ToString(),Y="1"}};
 }
 string file=id+".mps";File.WriteAllText(Path.Combine(output,file),mps);
 cases.Add(new{id,split,family,seed,file,expected,objective,witness});
}
File.WriteAllText(Path.Combine(output,"manifest.json"),JsonSerializer.Serialize(cases,new JsonSerializerOptions{WriteIndented=true})+"\n");
