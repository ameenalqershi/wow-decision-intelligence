using System.Numerics;
using System.Text.Json;
using Highs;
using IndustrialGeneralMath;
using WowDi.Research.Sparse;
if(args.Length is not (1 or 2 or 3))throw new ArgumentException("source");
SourceModel source;
try
{
    source=StrictMps.Read(args[0]);
    if(source.Model.Variables.Any(v=>v.Integer))throw new NotSupportedException("LP only");
}
catch(Exception e)when(e is FormatException or NotSupportedException or IOException or UnauthorizedAccessException or ArithmeticException or ArgumentException)
{Console.Error.WriteLine("source refused: "+e.GetType().Name);Environment.ExitCode=2;return;}
var m=source.Model;
bool repair=args.Length>=2&&args[1]=="--repair";
var starts=new int[m.Rows.Length];var indices=new List<int>();var vals=new List<double>();
for(int i=0;i<m.Rows.Length;i++){starts[i]=indices.Count;foreach(var (j,a) in m.Rows[i].Terms){indices.Add(j);vals.Add(a.ToDouble());}}
var model=new HighsModel(m.Variables.Select(v=>v.Cost.ToDouble()).ToArray(),
    m.Variables.Select(v=>v.Lower?.ToDouble()??-1e30).ToArray(),
    m.Variables.Select(v=>v.Upper?.ToDouble()??1e30).ToArray(),
    m.Rows.Select(r=>r.Lower?.ToDouble()??-1e30).ToArray(),
    m.Rows.Select(r=>r.Upper?.ToDouble()??1e30).ToArray(),
    starts,indices.ToArray(),vals.ToArray(),null,m.Offset.ToDouble(),HighsMatrixFormat.kRowwise,
    m.Maximize?HighsObjectiveSense.kMaximize:HighsObjectiveSense.kMinimize);
using var h=new HighsLpSolver();
h.setBoolOptionValue("output_flag",0);h.setIntOptionValue("threads",1);h.setIntOptionValue("random_seed",1);
h.setDoubleOptionValue("time_limit",10);
if(args.Length==3)
{
    int strategy=int.Parse(args[2]);
    h.setStringOptionValue("presolve","off");
    h.setStringOptionValue("solver","simplex");
    h.setIntOptionValue("simplex_strategy",strategy);
}
if(h.passLp(model)==HighsStatus.kError)throw new Exception("pass error");
h.run();var status=h.GetModelStatus();var sol=h.getSolution();
if(sol.colvalue is null||sol.rowdual is null||sol.colvalue.Length!=m.Variables.Length||sol.rowdual.Length!=m.Rows.Length)
    throw new Exception("no complete proposal");
// Approximation is ONLY a proposal. The verifier is a separate executable with no HiGHS dependency.
Q Approx(double v)
{
    var q=Q.FromDouble(v);var n=BigInteger.Abs(q.N);var d=q.D;
    BigInteger h0=0,h1=1,k0=1,k1=0;
    while(!d.IsZero)
    {
        var a=n/d;var h2=a*h1+h0;var k2=a*k1+k0;
        if(k2>1000000)break;
        h0=h1;h1=h2;k0=k1;k1=k2;
        if(Math.Abs(Q.Of(q.Sign*h1,k1).ToDouble()-v)<=1e-9*Math.Max(1,Math.Abs(v)))break;
        (n,d)=(d,n-a*d);
    }
    return k1.IsZero?q:Q.Of(q.Sign*h1,k1);
}
if(args.Length>=2&&(args[1]=="--basis"||repair))
{
    var basis=h.getBasis();
    var (x,y)=BasisRecovery.Recover(m,basis);
    if(repair)
    {
        var original=ExactLinear.Check(m,x,y);
        if(original.Status is Verdict.VerifiedFeasible or Verdict.CertifiedGap)
        {
            try
            {
                var candidate=ExactPivot.Solve(m,basis);
                // Keep original vectors unless the exact checker establishes full optimality.
                if(ExactLinear.Check(m,candidate.X,candidate.Y).Status==Verdict.ProvenOptimal)
                {
                    (x,y)=(candidate.X,candidate.Y);
                    Console.Error.WriteLine("exact_pivot_repair="+candidate.Pivots);
                }
            }
            catch(Exception e)when(e is NotSupportedException or ArithmeticException or ArgumentException or InvalidOperationException)
            {Console.Error.WriteLine("exact_pivot_refused="+e.GetType().Name);}
        }
    }
    var pp=m.Variables.Select((v,i)=>(v.Name,Value:x[i].ToString())).ToDictionary(z=>z.Name,z=>z.Value);
    var dd=m.Rows.Select((r,i)=>(r.Name,Value:y[i].ToString())).ToDictionary(z=>z.Name,z=>z.Value);
    Console.Error.WriteLine("solver_report="+status+" exact_basis_reconstruction");
    Console.WriteLine(JsonSerializer.Serialize(new{source=source.SourceSha256,semantic=source.SemanticSha256,kind="optimality",primal=pp,dual=dd}));return;
}
var primal=m.Variables.Select((v,i)=>(v.Name,Value:Approx(sol.colvalue[i]).ToString())).ToDictionary(x=>x.Name,x=>x.Value);
var dual=m.Rows.Select((r,i)=>(r.Name,Value:Approx((m.Maximize?-1:1)*sol.rowdual[i]).ToString())).ToDictionary(x=>x.Name,x=>x.Value);
Console.Error.WriteLine("solver_report="+status);
Console.WriteLine(JsonSerializer.Serialize(new{source=source.SourceSha256,semantic=source.SemanticSha256,kind="optimality",primal,dual}));
