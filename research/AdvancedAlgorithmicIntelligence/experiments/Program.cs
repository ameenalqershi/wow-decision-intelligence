using AdvancedResearch;
using IndustrialGeneralMath;
using WowDi.Research.Sparse;
using System.Diagnostics;

static void Check(bool b,string name){if(!b)throw new Exception(name);}
var ct=CancellationToken.None;
Variable[] vars=[new("x",-2,2,true,1),new("y",-2,2,true,-2)];
LinearRow a=new("a",-1,2,[(0,1),(1,2)]);
LinearRow b=new("b",-4,2,[(0,-2),(1,-4)]);
LinearRow c=new("c",-1,3,[(0,1),(1,2)]);
LinearRow d=new("d",null,2,[(0,1),(1,2)]);
LinearRow e=new("e",-6,null,[(0,-3),(1,-6)]);
var m=new LinearModel(false,5,vars,[a,b,c,d,e]);
var p=ParallelRows.Discover(m,ct);
Check(p.Length==2 && RowProof.Verify(m,p,ct),"negative scale and infinity");
Check(!RowProof.Verify(m,[p[0] with {Scale=1}],ct),"forged scale");
Check(!RowProof.Verify(m,[p[0],p[0]],ct),"duplicate removal");
Check(!RowProof.Verify(m,[new(1,0,-2),new(2,1,1)],ct),"invalid chain");
Check(!RowProof.Verify(m,[new(999,0,1)],ct),"invalid index");
Check(!RowProof.Verify(m with {Rows=[a,b with {Upper=3},c,d,e]},p,ct),"modified bounds");
Check(!RowProof.Verify(m with {Rows=[a,b with {Terms=[(0,-2),(1,-5)]},c,d,e]},p,ct),"modified coefficient");
using(var cancel=new CancellationTokenSource()){cancel.Cancel();try{ParallelRows.Discover(m,cancel.Token);throw new Exception("cancel");}catch(OperationCanceledException){}}
Check(!RowProof.Verify(m with {Rows=[a,b,a with {Name="copy"}]},[new(1,0,-2),new(2,1,Q.Of(-1,2))],ct),"removed witness dependency");
Check(!RowProof.Verify(m,[p[0] with {Scale=0}],ct),"zero scale");
Check(ParallelRows.Discover(m with {Rows=new LinearRow[100001]},ct).Length==0,"resource decline");
Check(ParallelRows.Discover(m with {Rows=[a,a with {Terms=[(0,1),(0,2)]}]},ct).Length==0,"noncanonical decline");
int checks=0;
var rng=new Random(20261201);
for(int t=0;t<1000;t++)
{
    int x=rng.Next(1,5),y=rng.Next(-5,6);if(y==0)y=1;
    int lo=rng.Next(-8,0),hi=rng.Next(0,9),k=rng.Next(-5,6);if(k==0)k=1;
    Q scale=Q.Of(k,3);
    LinearRow r=new("r",lo,hi,[(0,x),(1,y)]);
    LinearRow s=new("s",scale.Sign>0?lo*scale:hi*scale,scale.Sign>0?hi*scale:lo*scale,[(0,x*scale),(1,y*scale)]);
    var z=m with {Rows=[r,s,c]};
    var w=ParallelRows.Discover(z,ct);Check(w.Length>=1,"duplicate missed");
    var reduced=RowProof.Apply(z,w,ct);
    for(int i=-2;i<=2;i++)for(int j=-2;j<=2;j++)
    {
        var full=ExactLinear.Check(z,[i,j],null);
        var small=ExactLinear.Check(reduced,[i,j],null);
        Check(full.Status==small.Status && full.Objective==small.Objective,"feasible set/objective");checks++;
    }
}
Console.WriteLine($"oracle_assignments={checks}; targeted_checks=12; PASS");
foreach(int count in new[]{1000,10000,100000})
{
    var rows=Enumerable.Range(0,count).Select(i=>a with {Name=i.ToString()}).ToArray();
    var model=m with {Rows=rows};
    var sw=Stopwatch.StartNew();var plan=ParallelRows.Discover(model,ct);var discovery=sw.Elapsed.TotalMilliseconds;
    sw.Restart();var verified=RowProof.Verify(model,plan,ct);var verification=sw.Elapsed.TotalMilliseconds;
    Check(verified&&plan.Length==count-1,"scale");
    Console.WriteLine($"rows={count}; variables=2; nnz={2*count}; removed={plan.Length}; discover_ms={discovery:F2}; verify_ms={verification:F2}");
}
