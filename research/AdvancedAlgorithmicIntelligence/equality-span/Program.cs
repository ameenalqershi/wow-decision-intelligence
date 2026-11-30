using AdvancedResearch.Rank;
using AdvancedResearch.Dominance;
using IndustrialGeneralMath;
using WowDi.Research.Sparse;
using AdvancedResearch.Span;
using System.Diagnostics;
using System.Numerics;
static void Check(bool b,string label){if(!b)throw new Exception(label);}
static LinearRow Eq(string name,Q rhs,params (int,Q)[] terms)=>new(name,rhs,rhs,terms);
var ct=CancellationToken.None;
Variable[] vars=[new("x",-2,2,true,1),new("y",-2,2,false,2),new("z",-2,2,true,0)];
var a=Eq("a",1,(0,1),(1,1));var b=Eq("b",0,(1,1),(2,1));
var c=Eq("c",2,(0,2),(1,-1),(2,-3));
var m=new LinearModel(false,0,vars,[a,b,c,new("ineq",null,9,[(0,1)])]);
var p=SpanProducer.Discover(m,ct);
var equal=m with{Rows=[a,b,c]};
var rankMatrix=new SparseMatrix(3,equal.Rows.Select(r=>r.Terms).ToArray());
var minor=RankProducer.Discover(rankMatrix,103,ct)!;
var rankPlan=SpanProducer.Discover(equal,ct);
if(args.Length==2&&args[0]=="--export"){Directory.CreateDirectory(args[1]);var bytes=ProofWire.Encode(ProofWire.From(equal,"synthetic-tenant","span-source","r1"));var hash=ProofWire.Hash(bytes);File.WriteAllBytes(Path.Combine(args[1],"model.json"),bytes);File.WriteAllBytes(Path.Combine(args[1],"proof.json"),ProofWire.Encode(SpanWire.From(hash,rankPlan,minor)));File.WriteAllText(Path.Combine(args[1],"source.sha256"),hash);return;}
Check(RankVerifier.Verify(rankMatrix,minor,ct)==new RankReceipt(2,3,false),"modular interval before algebraic upper");
Check(SpanRank.Verify(equal,rankPlan,minor,ct)==new RankReceipt(2,2,true),"algebraic upper exact rank");
Check(SpanRank.Verify(m,p,minor,ct) is null,"mixed row rank profile declined");
Check(SpanRank.Verify(equal,new([]),minor,ct)==new RankReceipt(2,3,false),"no false exact rank");
Check(SpanRank.Verify(equal,rankPlan,new(103,[0,1,2],[0,1,2]),ct) is null,"forged full rank");
Check(p.Reductions.Length==1&&p.Contradiction is null&&p.Reductions[0].Removed==2,"nonproportional dependency");
Check(SpanProof.Verify(m,p,ct),"valid proof");
Check(!SpanProof.Verify(m,new([new(2,[(0,2),(1,-2)])]),ct),"wrong combination");
Check(!SpanProof.Verify(m,new([new(2,[(0,2),(3,-3)])]),ct),"inequality source");
Check(!SpanProof.Verify(m,new([new(2,[(0,2),(0,-3)])]),ct),"duplicate source");
Check(!SpanProof.Verify(m,new([p.Reductions[0],p.Reductions[0]]),ct),"duplicate reduction");
Check(!SpanProof.Verify(m,new([new(0,[(0,1)])]),ct),"self dependency");
Check(!SpanProof.Verify(m,new([new(0,[(1,Q.Of(3,2)),(2,Q.Of(1,2))]),p.Reductions[0]]),ct),"removed dependency");
var bad=m with{Rows=[a,b,c with{Lower=3,Upper=3}]};
Check(!SpanProof.Verify(bad,p,ct),"changed rhs");
var contradiction=SpanProducer.Discover(bad,ct);
Check(contradiction.Contradiction is not null&&SpanProof.Verify(bad,contradiction,ct),"certified inconsistent equations");
Check(!SpanProof.Verify(m,contradiction,ct),"forged contradiction");
try{SpanProof.Apply(bad,contradiction,ct);throw new Exception("contradiction not reduction");}catch(ArgumentException){}
var zero=m with{Rows=[Eq("zero",0),Eq("bad-zero",1)]};
var zp=SpanProducer.Discover(zero,ct);
Check(zp.Reductions.Length==1&&zp.Contradiction is not null&&SpanProof.Verify(zero,zp,ct),"zero row contradiction");
Check(SpanProducer.Discover(m with{Rows=[a,c with{Terms=[(0,1),(0,2)]}]},ct).Reductions.Length==0,"malformed support");
Check(SpanProducer.Discover(m with{Rows=new LinearRow[100001]},ct).Reductions.Length==0,"dimension cap");
using(var cancel=new CancellationTokenSource()){cancel.Cancel();try{SpanProducer.Discover(m,cancel.Token);throw new Exception("cancel");}catch(OperationCanceledException){}}
var big=Q.Of(BigInteger.One<<4095,1);
var wide=m with{Rows=[Eq("wide",0,(0,Q.Of(1,BigInteger.One<<4095)),(1,big)),Eq("tail",0,(0,1))]};
var wp=SpanProducer.Discover(wide,ct);
Check(wp.Reductions.Length==0&&wp.Contradiction is null,"bounded arithmetic decline");
var dm=m with{Variables=[vars[0] with{Cost=1},vars[1] with{Cost=1},vars[2] with{Cost=0}]};
var dr=SpanProof.Apply(dm,p,ct);Q[] x=[1,0,0],y=[1,0,0];
var d1=ExactLinear.Check(dr,x,y);var d2=ExactLinear.Check(dm,x,SpanProof.LiftDual(dm,p,y,ct));
Check(d1.Status==Verdict.ProvenOptimal&&d1==d2,"dual lifting");
try{SpanProof.LiftDual(dm,p,[1],ct);throw new Exception("bad dual length");}catch(ArgumentException){}
var rng=new Random(20261204);int checks=0,conflicts=0;
for(int t=0;t<1500;t++)
{
    Q rhs1=Q.Of(rng.Next(-4,5),2),rhs2=Q.Of(rng.Next(-4,5),2);
    Q k=Q.Of(rng.Next(1,7),3),l=Q.Of(rng.Next(-6,-1),2);
    Q v=Q.Of(rng.Next(1,5),2);
    var first=Eq("r1",rhs1,(0,1),(1,v));var second=Eq("r2",rhs2,(1,1),(2,1));
    var sum=Eq("sum",k*rhs1+l*rhs2,(0,k),(1,k*v+l),(2,l));
    sum=sum with{Terms=sum.Terms.Where(t=>t.Value!=0).ToArray()};
    var z=m with{Maximize=t%2==0,Rows=[first,second,sum]};
    var proof=SpanProducer.Discover(z,ct);
    Check(proof.Reductions.Length==1&&proof.Contradiction is null,"expected general dependency");
    var reduced=SpanProof.Apply(z,proof,ct);
    for(int i=-2;i<=2;i++)for(int j=-4;j<=4;j++)for(int h=-2;h<=2;h++)
    {
        Q[] point=[i,Q.Of(j,2),h];
        var full=ExactLinear.Check(z,point,null);var small=ExactLinear.Check(reduced,point,null);
        Check(full.Status==small.Status&&full.Objective==small.Objective,"mixed oracle");checks++;
    }
    var wrong=z with{Rows=[first,second,sum with{Lower=sum.Lower!.Value+1,Upper=sum.Upper!.Value+1}]};
    var cp=SpanProducer.Discover(wrong,ct);
    Check(cp.Contradiction is not null&&SpanProof.Verify(wrong,cp,ct),"conflict");
    // Independently check Farkas certificate with existing exact checker.
    var witness=cp.Contradiction!;var prices=new Q[3];prices[witness.Removed]=1;
    foreach(var (i,w) in witness.Terms)prices[i]=-w;
    Check(ExactLinear.Infeasible(wrong,prices).Status==Verdict.ProvenInfeasible,"Farkas oracle");conflicts++;
}
Console.WriteLine($"models=1500; mixed_grid_checks={checks}; independent_infeasibility_checks={conflicts}; targeted_checks=24; PASS");
foreach(int blocks in new[]{100,1000,10000,30000})
{
    var rows=new LinearRow[blocks*3];var variables=new Variable[blocks*3];
    for(int i=0;i<blocks;i++)
    {
        int j=i*3;
        for(int h=0;h<3;h++)variables[j+h]=new("x"+(j+h),-2,2,h%2==0,1);
        rows[j]=Eq("a"+i,1,(j,1),(j+1,1));
        rows[j+1]=Eq("b"+i,0,(j+1,1),(j+2,1));
        rows[j+2]=Eq("c"+i,2,(j,2),(j+1,-1),(j+2,-3));
    }
    var z=new LinearModel(false,0,variables,rows);var sw=Stopwatch.StartNew();
    var proof=SpanProducer.Discover(z,ct);double discovery=sw.Elapsed.TotalMilliseconds;
    sw.Restart();var ok=SpanProof.Verify(z,proof,ct);double verify=sw.Elapsed.TotalMilliseconds;
    Check(ok&&proof.Reductions.Length==blocks&&proof.Contradiction is null,"scale");
    Console.WriteLine($"rows={rows.Length}; vars={variables.Length}; nnz={blocks*7}; removed={proof.Reductions.Length}; discovery_ms={discovery:F2}; verification_ms={verify:F2}");
}
