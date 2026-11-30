#:property PublishAot=false
#:property JsonSerializerIsReflectionEnabledByDefault=true
using System.Globalization;
using System.Text;
using System.Text.Json;
CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
string output=args[0];Directory.CreateDirectory(output);
if(File.Exists(Path.Combine(output,"manifest.json")))throw new IOException("Already frozen");
var manifest=new List<object>();
foreach(var split in new[]{"calibration","evaluation"})
foreach(var (family,offset) in new[]{("signed-min",100),("signed-max",200),("mixed-tight",300)})
for(int k=0;k<(split=="calibration"?1:3);k++)
{
 int seed=(split=="calibration"?51000:95000)+offset+k;
 var rng=new Random(seed);int n=8*(k+1);
 bool max=family=="signed-max",mixed=family=="mixed-tight";
 int sense=max?-1:1;
 int[,] a=new int[n,n];int[] x2=new int[n],y=new int[n],rhs2=new int[n],cost=new int[n];
 char[] rowType=new char[n];
 for(int i=0;i<n;i++)
 {
  x2[i]=rng.Next(1,13);if(mixed&&i%2==0)x2[i]=2*rng.Next(1,7);
  rowType[i]="GLE"[i%3];y[i]=rng.Next(1,7)*(rowType[i]=='L'?-1:1);
  if(rowType[i]=='E'&&rng.Next(2)==0)y[i]=-y[i];
  int sum=0;
  for(int j=0;j<n;j++)if(i!=j){a[i,j]=rng.Next(-3,4);sum+=Math.Abs(a[i,j]);}
  a[i,i]=sum+rng.Next(1,5);
 }
 for(int i=0;i<n;i++)for(int j=0;j<n;j++){rhs2[i]+=a[i,j]*x2[j];cost[j]+=sense*a[i,j]*y[i];}
 int offset2=rng.Next(-15,16);
 string Dec(int v)=>(v/2m).ToString(CultureInfo.InvariantCulture);
 string Rat(int v)=>v%2==0?(v/2).ToString():$"{v}/2";
 string id=$"{split}-{family}-{k}",file=id+".mps";
 var m=new StringBuilder();m.AppendLine("NAME M");m.AppendLine(max?"OBJSENSE MAX":"OBJSENSE MIN");m.AppendLine("ROWS");m.AppendLine(" N OBJ");
 for(int i=0;i<n;i++)m.AppendLine($" {rowType[i]} R{i}");
 m.AppendLine(" L SLACK");m.AppendLine("COLUMNS");
 for(int j=0;j<n;j++)
 {
  bool integral=mixed&&j%2==0;
  if(integral)m.AppendLine($" MARK{j}A 'MARKER' 'INTORG'");
  m.AppendLine($" X{j} OBJ {cost[j]}");
  for(int i=0;i<n;i++)if(a[i,j]!=0)m.AppendLine($" X{j} R{i} {a[i,j]}");
  m.AppendLine($" X{j} SLACK {(j%2==0?1:-1)}");
  if(integral)m.AppendLine($" MARK{j}B 'MARKER' 'INTEND'");
 }
 m.AppendLine("RHS");m.AppendLine($" RHS OBJ {Dec(-offset2)}");
 for(int i=0;i<n;i++)m.AppendLine($" RHS R{i} {Dec(rhs2[i])}");
 int slack2=x2.Select((v,j)=>j%2==0?v:-v).Sum()+4;
 m.AppendLine($" RHS SLACK {Dec(slack2)}");
 m.AppendLine("RANGES");m.AppendLine(" RNG SLACK 4");
 m.AppendLine("BOUNDS");
 for(int j=0;j<n;j++){m.AppendLine($" LO B X{j} -1");m.AppendLine($" UP B X{j} 8");}
 m.AppendLine("ENDATA");File.WriteAllText(Path.Combine(output,file),m.ToString());
 int z2=offset2+x2.Zip(cost,(x,c)=>x*c).Sum();
 var primal=Enumerable.Range(0,n).ToDictionary(j=>"X"+j,j=>Rat(x2[j]));
 var dual=Enumerable.Range(0,n).ToDictionary(i=>"R"+i,i=>y[i].ToString());dual.Add("SLACK","0");
 object witness=new{kind="optimality",primal,dual};
 manifest.Add(new{id,split,family,seed,file,expected="ProvenOptimal",objective=Rat(z2),variables=n,rows=n+1,witness});
}
File.WriteAllText(Path.Combine(output,"manifest.json"),JsonSerializer.Serialize(manifest,new JsonSerializerOptions{WriteIndented=true})+"\n");
