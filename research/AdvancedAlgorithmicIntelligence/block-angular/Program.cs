using AdvancedResearch.Blocks;
using AdvancedResearch.Dominance;
using IndustrialGeneralMath;
using WowDi.Research.Sparse;
using System.Diagnostics;
static void Check(bool b,string label){if(!b)throw new Exception(label);}
static LinearModel Fixture(int blocks,bool link=true)
{
    var vars=new Variable[3*blocks];var rows=new List<LinearRow>();
    for(int i=0;i<blocks;i++)
    {
        int j=3*i;for(int k=0;k<3;k++)vars[j+k]=new("x"+(j+k),0,1,true,k==0?1:2);
        rows.Add(new("local"+i,1,1,[(j,1),(j+1,1),(j+2,1)]));
    }
    if(link)rows.Add(new("master",blocks,blocks,Enumerable.Range(0,blocks).Select(i=>(3*i,(Q)1)).ToArray()));
    return new(false,7,vars,rows.ToArray());
}
var ct=CancellationToken.None;var m=Fixture(4);var p=BlockProducer.Discover(m,3,ct)!;
Check(BlockProof.Verify(m,p,ct)==new BlockReceipt(4,4,1,12,4,3),"block detection");
if((args.Length==2&&args[0]=="--export")||(args.Length==3&&args[0]=="--export-scale"))
{
    var fixture=args[0]=="--export-scale"?Fixture(int.Parse(args[2])):m;var partition=BlockProducer.Discover(fixture,3,ct)!;
    Directory.CreateDirectory(args[1]);var bytes=ProofWire.Encode(ProofWire.From(fixture,"synthetic-tenant","block-source","r1"));var hash=ProofWire.Hash(bytes);
    File.WriteAllBytes(Path.Combine(args[1],"model.json"),bytes);File.WriteAllBytes(Path.Combine(args[1],"proof.json"),ProofWire.Encode(new BlockWire("aai-block/1",hash,partition,Enumerable.Repeat("0",fixture.Rows.Length).ToArray())));
    File.WriteAllText(Path.Combine(args[1],"source.sha256"),hash);return;
}
Check(BlockProof.Verify(m,p with{RowOwner=[0,1,2,3,0]},ct) is null,"master falsely local");
Check(BlockProof.Verify(m,p with{ColumnOwner=[0,0,0,1,1,1,2,2,2,3,3,4]},ct) is null,"unknown column owner");
Check(BlockProof.Verify(m,p with{BlockCount=5},ct) is null,"empty block");
Check(BlockProof.Verify(m,p with{RowOwner=[0,1,2,3]},ct) is null,"missing row");
Check(BlockProof.Verify(m,p with{RowOwner=[-1,1,2,3,-1]},ct) is null,"wrong local classification");
Check(BlockProof.Verify(m,p with{ColumnOwner=[1,1,1,0,0,0,2,2,2,3,3,3]},ct) is null,"canonical ids");
var sparse=m with{Rows=m.Rows.Append(new("sparse-link",0,1,[(0,1),(3,1)])).ToArray()};
var sp=BlockProducer.Discover(sparse,3,ct)!;Check(BlockProof.Verify(sparse,sp,ct) is not null&&sp.RowOwner[0]==-1&&sp.RowOwner[^1]>=0,"greedy sparse cross tradeoff");
var empty=m with{Rows=m.Rows.Append(new("zero",0,0,[])).ToArray()};
Check(BlockProducer.Discover(empty,3,ct)!.RowOwner[^1]==-1,"zero row retained");
Check(BlockProducer.Discover(m,0,ct) is null,"invalid cap");
Check(BlockProducer.Discover(m with{Rows=[m.Rows[0] with{Terms=[(0,1),(0,2)]}]},3,ct) is null,"malformed matrix");
using(var cancel=new CancellationTokenSource()){cancel.Cancel();try{BlockProducer.Discover(m,3,cancel.Token);throw new Exception("cancel");}catch(OperationCanceledException){}}
var optimal=BlockBound.Evaluate(m,p,new Q[m.Rows.Length],ct);
Check(optimal.Status=="ProvenOptimal"&&optimal.Objective==11&&optimal.Bound==11,"exact linked optimum");
var maxim=m with{Maximize=true,Variables=m.Variables.Select((v,j)=>v with{Cost=j%3==0?2:1}).ToArray()};
var max=BlockBound.Evaluate(maxim,p,new Q[m.Rows.Length],ct);
Check(max.Status=="ProvenOptimal"&&max.Bound==15,"maximize and offset");
var constrained=m with{Rows=m.Rows.Select((r,i)=>i==4?r with{Lower=0,Upper=0}:r).ToArray()};
var bound=BlockBound.Evaluate(constrained,p,new Q[5],ct);
Check(bound.Status=="BoundOnly"&&bound.Bound==11&&bound.Point is null,"master violation not feasible");
var tightened=BlockBound.Evaluate(constrained,p,[0,0,0,0,-2],ct);
Check(tightened.Status=="ProvenOptimal"&&tightened.Objective==15,"nonzero master multiplier");
Check(BlockBound.Evaluate(m,p,[1,0,0,0,0],ct).Status=="Declined","local multiplier refused");
Check(BlockBound.Evaluate(m with{Rows=m.Rows.Select((r,i)=>i==4?r with{Upper=null}:r).ToArray()},p,[0,0,0,0,-1],ct).Status=="Declined","infinite side");
Check(BlockBound.Evaluate(m with{Variables=m.Variables.Select((v,j)=>j==0?v with{Integer=false}:v).ToArray()},p,new Q[5],ct).Status=="Declined","continuous decline");
Check(BlockBound.Evaluate(m with{Variables=m.Variables.Select((v,j)=>j==0?v with{Upper=null}:v).ToArray()},p,new Q[5],ct).Status=="Declined","unbounded domain");
var wide=m with{Variables=m.Variables.Select((v,j)=>j==0?v with{Upper=100000}:v).ToArray()};
Check(BlockBound.Evaluate(wide,p,new Q[5],ct).Status=="Declined","assignment budget");
var rounded=new LinearModel(false,Q.Of(1,3),[new("x",Q.Of(-3,2),Q.Of(5,2),true,Q.Of(-1,2)),new("y",-1,1,true,Q.Of(1,2))],[]);
var round=BlockBound.Evaluate(rounded,BlockProducer.Discover(rounded,1,ct)!,[],ct);
Check(round.Status=="ProvenOptimal"&&round.Objective==Q.Of(-7,6),"fractional box rounding and objective");
var fractional=BlockBound.Evaluate(constrained,p,[0,0,0,0,Q.Of(-3,2)],ct);
Check(fractional.Status=="ProvenOptimal"&&fractional.Objective==15,"fractional multiplier");
var contradiction=m with{Rows=m.Rows.Append(new("impossible-zero",1,null,[])).ToArray()};
var zplan=BlockProducer.Discover(contradiction,3,ct)!;
Check(BlockBound.Evaluate(contradiction,zplan,new Q[6],ct).Status=="BoundOnly","zero support constraint not lost");
var oneBlock=BlockProducer.Discover(m,100,ct)!;
Check(oneBlock.BlockCount==1&&BlockProof.Verify(m,oneBlock,ct)!.LinkingRows==0,"full connected partition");
var rng=new Random(20261206);int checks=0,certified=0,only=0;
for(int t=0;t<600;t++)
{
    var z=Fixture(2) with{Maximize=t%2==0,Offset=rng.Next(-4,5)};
    z=z with{Variables=z.Variables.Select(v=>v with{Cost=rng.Next(-4,5)}).ToArray(),Rows=z.Rows.Select((r,i)=>i==2?r with{Lower=0,Upper=rng.Next(0,3),Terms=[(0,1),(1,1),(3,1),(4,1)]}:r).ToArray()};
    var plan=BlockProducer.Discover(z,3,ct)!;Check(plan.RowOwner[2]==-1,"oracle fixture master");Q? exact=null;
    for(int mask=0;mask<64;mask++)
    {
        var x=Enumerable.Range(0,6).Select(j=>(Q)((mask>>j)&1)).ToArray();var result=ExactLinear.Check(z,x,null);
        if(result.Status==Verdict.VerifiedFeasible&&(exact is null||(z.Maximize?result.Objective>exact:result.Objective<exact)))exact=result.Objective;
    }
    Check(exact is not null,"oracle feasible");
    foreach(int y in new[]{-3,-1,0,1,3})
    {
        var rec=BlockBound.Evaluate(z,plan,[0,0,y],ct);
        Check(rec.Bound is {} b&&(z.Maximize?b>=exact:b<=exact),"weak duality oracle");
        if(rec.Status=="ProvenOptimal"){Check(rec.Objective==exact,"optimal oracle");certified++;}
        else if(rec.Status=="BoundOnly"){Check(rec.Point is null&&rec.Objective is null,"no false primal");only++;}
        else Check(rec.Status=="CertifiedGap","valid gap");checks++;
    }
}
Console.WriteLine($"models=600; bound_oracle_checks={checks}; proven_optimal={certified}; bound_only={only}; targeted_checks=25; PASS");
foreach(int n in new[]{100,1000,10000,30000})
{
    var z=Fixture(n);var sw=Stopwatch.StartNew();var plan=BlockProducer.Discover(z,3,ct)!;double discovery=sw.Elapsed.TotalMilliseconds;
    sw.Restart();var receipt=BlockProof.Verify(z,plan,ct)!;double verify=sw.Elapsed.TotalMilliseconds;
    Check(receipt.Blocks==n&&receipt.LinkingRows==1&&receipt.LargestBlock==3,"scale detection");
    sw.Restart();var res=BlockBound.Evaluate(z,plan,new Q[z.Rows.Length],ct);double solve=sw.Elapsed.TotalMilliseconds;
    Check(res.Status=="ProvenOptimal"&&res.Objective==n+7,"scale bound");
    Console.WriteLine($"blocks={n}; rows={z.Rows.Length}; vars={z.Variables.Length}; nnz={z.Rows.Sum(r=>r.Terms.Length)}; linking={receipt.LinkingRows}; discovery_ms={discovery:F2}; verify_ms={verify:F2}; bound_ms={solve:F2}; assignments={res.Assignments}; objective={res.Objective}");
}
