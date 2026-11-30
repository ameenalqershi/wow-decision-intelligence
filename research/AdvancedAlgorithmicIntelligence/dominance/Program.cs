using AdvancedResearch.Dominance;
using IndustrialGeneralMath;
using WowDi.Research.Sparse;
using System.Diagnostics;

static void Check(bool b,string name){if(!b)throw new Exception(name);}
var ct=CancellationToken.None;
Variable[] vars=[new("x",-2,2,true,1),new("y",-2,2,false,-2)];
LinearRow r0=new("lo",1,null,[(0,1),(1,2)]);
LinearRow r1=new("hi",-8,null,[(0,-2),(1,-4)]); // z <=4
LinearRow r2=new("wide",0,5,[(0,1),(1,2)]);
LinearRow r3=new("wide-negative",-18,0,[(0,-3),(1,-6)]);
var m=new LinearModel(false,5,vars,[r0,r1,r2,r3]);
var p=DominanceProducer.Discover(m,ct);
if(args.Length==2&&args[0]=="--export"){Directory.CreateDirectory(args[1]);var bytes=ProofWire.Encode(ProofWire.From(m,"synthetic-tenant","synthetic-source","r1"));var hash=ProofWire.Hash(bytes);File.WriteAllBytes(Path.Combine(args[1],"model.json"),bytes);File.WriteAllBytes(Path.Combine(args[1],"proof.json"),ProofWire.Encode(ProofWire.From(hash,p)));File.WriteAllText(Path.Combine(args[1],"source.sha256"),hash);return;}
Check(p.Length==2&&p[0].Lower?.Retained==0&&p[0].Upper?.Retained==1&&p[1].Lower?.Retained==1&&p[1].Upper?.Retained==0,"two independent sides");
Check(DominanceProof.Verify(m,p,ct),"valid plan");
Check(!DominanceProof.Verify(m,[p[0] with{Upper=null}],ct),"missing finite side");
Check(!DominanceProof.Verify(m,[p[0] with{Lower=new(0,2)}],ct),"false scale");
Check(!DominanceProof.Verify(m,[p[0] with{Upper=new(0,1)}],ct),"wrong side");
Check(!DominanceProof.Verify(m,[p[0],p[0]],ct),"duplicate");
Check(!DominanceProof.Verify(m,[p[0],p[1] with{Upper=new(2,-3)}],ct),"removed dependency");
Check(!DominanceProof.Verify(m,[p[0] with{Removed=-1}],ct),"index");
Check(!DominanceProof.Verify(m with{Rows=[r0,r1 with{Lower=-12},r2,r3]},p,ct),"weakened retained side");
Check(!DominanceProof.Verify(m with{Rows=[r0,r1 with{Terms=[(0,-2),(1,-5)]},r2,r3]},p,ct),"wrong coefficient");
Check(DominanceProducer.Discover(m with{Rows=[r0,r1 with{Terms=[(0,-2),(0,-4)]}]},ct).Length==0,"malformed model decline");
Check(DominanceProducer.Discover(m with{Rows=new LinearRow[100001]},ct).Length==0,"budget decline");
using(var c=new CancellationTokenSource()){c.Cancel();try{DominanceProducer.Discover(m,c.Token);throw new Exception("cancel");}catch(OperationCanceledException){}}
var vacuous=m with{Rows=[r0 with{Lower=null},r1 with{Lower=null}]};
Check(DominanceProducer.Discover(vacuous,ct).Length==1,"vacuous");
var contradiction=m with{Rows=[r0 with{Lower=6},r1,r2,r3]};
Check(DominanceProducer.Discover(contradiction,ct).Length==2,"contradictory intersection preserved");
var dualModel=m with{Offset=0,Variables=[vars[0] with{Cost=1},vars[1] with{Cost=2}]};
var reducedDual=DominanceProof.Apply(dualModel,p,ct);
var primal=new Q[]{1,0};var dual=new Q[]{1,0};
var reducedReceipt=ExactLinear.Check(reducedDual,primal,dual);
var liftedReceipt=ExactLinear.Check(dualModel,primal,DominanceProof.LiftDual(dualModel,p,dual,ct));
Check(reducedReceipt.Status==Verdict.ProvenOptimal&&reducedReceipt==liftedReceipt,"zero price dual lifting");
try{DominanceProof.LiftDual(dualModel,p,[1],ct);throw new Exception("wrong dual length");}catch(ArgumentException){}
var rng=new Random(20261202);int checks=0;
for(int t=0;t<1200;t++)
{
    int x=rng.Next(1,7),y=rng.Next(-6,7);if(y==0)y=1;
    var rows=new List<LinearRow>();
    for(int j=0;j<8;j++)
    {
        int k=rng.Next(-7,8);if(k==0)k=1;Q scale=Q.Of(k,3);
        Q? lo=j%4==0?null:Q.Of(rng.Next(-8,5),2);
        Q? hi=j%5==0?null:Q.Of(rng.Next(5,12),2);
        rows.Add(new("r"+j,scale.Sign>0?lo*scale:hi*scale,scale.Sign>0?hi*scale:lo*scale,[(0,x*scale),(1,y*scale)]));
    }
    rows.Add(new("nonparallel",-7,8,[(0,1),(1,0==y?2:y+10)]));
    var z=m with{Maximize=t%2==0,Rows=rows.ToArray()};
    var w=DominanceProducer.Discover(z,ct);
    Check(w.Length>=6,"parallel group reduction");
    var reduced=DominanceProof.Apply(z,w,ct);
    for(int i=-2;i<=2;i++)for(int j=-4;j<=4;j++)
    {
        var a=ExactLinear.Check(z,[i,Q.Of(j,2)],null);
        var b=ExactLinear.Check(reduced,[i,Q.Of(j,2)],null);
        Check(a.Status==b.Status&&a.Objective==b.Objective,"mixed sample original/reduced");checks++;
    }
}
Console.WriteLine($"mixed_grid_checks={checks}; models=1200; targeted_checks=17; PASS");
foreach(int count in new[]{1000,10000,100000})
{
    var rows=Enumerable.Range(0,count).Select(i=>new LinearRow(i.ToString(),i%31-31,31+i%29,[(0,1),(1,2)])).ToArray();
    var z=m with{Rows=rows};
    var sw=Stopwatch.StartNew();var w=DominanceProducer.Discover(z,ct);var discover=sw.Elapsed.TotalMilliseconds;
    sw.Restart();var ok=DominanceProof.Verify(z,w,ct);var verify=sw.Elapsed.TotalMilliseconds;
    Check(ok&&w.Length>=count-2,"scale");
    Console.WriteLine($"rows={count}; vars=2; nnz={2*count}; removed={w.Length}; discover_ms={discover:F2}; verify_ms={verify:F2}");
}
