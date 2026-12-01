using AdvancedResearch.Blocks;
using AdvancedResearch.Search;
using AdvancedResearch.Multi;
using AdvancedResearch.Dominance;
using IndustrialGeneralMath;
using WowDi.Research.Sparse;
using System.Diagnostics;
static void Check(bool ok,string label){if(!ok)throw new Exception(label);}
static LinearModel Fixture(int n,int cap1,int cap2,int[]? costs=null,int[]? w1=null,int[]? w2=null)
{
    var variables=new Variable[2*n];var rows=new List<LinearRow>();
    for(int i=0;i<n;i++){int j=2*i;variables[j]=new("x"+j,0,1,true,costs?[i]??-5);variables[j+1]=new("x"+(j+1),0,1,true,0);rows.Add(new("local"+i,1,1,[(j,1),(j+1,1)]));}
    rows.Add(new("capacity1",null,cap1,Enumerable.Range(0,n).Where(i=>(w1?[i]??(i%2==0?1:0))!=0).Select(i=>(2*i,(Q)(w1?[i]??1))).ToArray()));
    rows.Add(new("capacity2",null,cap2,Enumerable.Range(0,n).Where(i=>(w2?[i]??(i%2!=0?1:0))!=0).Select(i=>(2*i,(Q)(w2?[i]??1))).ToArray()));
    return new(false,7,variables,rows.ToArray());
}
var ct=CancellationToken.None;var m=Fixture(8,2,2);var plan=BlockProducer.Discover(m,2,ct)!;var result=MultiProducer.Discover(m,plan,ct)!;
Check(result.Receipt.Status=="ProvenOptimal"&&result.ZeroBound==-33&&result.Receipt.Bound==-13&&result.Repairs>0,"two master optimal");
if((args.Length==2&&args[0]=="--export")||(args.Length==3&&args[0]=="--export-scale"))
{
    int n=args[0]=="--export-scale"?int.Parse(args[2]):8;var z=Fixture(n,n/4,n/4);
    var r=MultiProducer.Discover(z,BlockProducer.Discover(z,2,ct)!,ct)!;
    Directory.CreateDirectory(args[1]);var bytes=ProofWire.Encode(ProofWire.From(z,"synthetic-tenant","multi-master-source","r1"));var hash=ProofWire.Hash(bytes);
    File.WriteAllBytes(Path.Combine(args[1],"model.json"),bytes);File.WriteAllBytes(Path.Combine(args[1],"proof.json"),ProofWire.Encode(new SearchWire("aai-search/1",hash,r.Certificate.Plan,r.Certificate.Multipliers.Select(x=>x.ToString()).ToArray(),r.Certificate.Point?.Select(x=>x.ToString()).ToArray())));File.WriteAllText(Path.Combine(args[1],"source.sha256"),hash);return;
}
Check(result.Certificate.Multipliers[^1]==-5&&result.Certificate.Multipliers[^2]==-5,"both multipliers nonzero");
Check(SearchProof.Verify(m,result.Certificate with{Point=new Q[16]},ct) is null,"tampered primal");
Check(SearchProof.Verify(m,result.Certificate with{Point=null},ct)?.Status=="BoundOnly","bound only");
var wrong=(Q[])result.Certificate.Multipliers.Clone();wrong[^1]=5;Check(SearchProof.Verify(m,result.Certificate with{Multipliers=wrong},ct) is null,"invalid side");
var max=m with{Maximize=true,Variables=m.Variables.Select(v=>v with{Cost=-v.Cost}).ToArray()};
Check(MultiProducer.Discover(max,plan,ct)!.Receipt.Objective==27,"max and offset");
var eq=m with{Rows=m.Rows.Select((r,i)=>i>=8?r with{Lower=r.Upper}:r).ToArray()};
Check(MultiProducer.Discover(eq,plan,ct)!.Receipt.Status=="ProvenOptimal","equality");
var impossible=m with{Rows=m.Rows.Select((r,i)=>i>=8?r with{Lower=1,Upper=1,Terms=r.Terms.Select(t=>(t.Column,(Q)2)).ToArray()}:r).ToArray()};
Check(MultiProducer.Discover(impossible,plan,ct)!.Receipt.Status=="BoundOnly","failed repair no infeasibility");
Check(MultiProducer.Discover(m with{Variables=m.Variables.Select((v,j)=>j==0?v with{Integer=false}:v).ToArray()},plan,ct) is null,"continuous declined");
var fractional=m with{Variables=m.Variables.Select(v=>v with{Cost=v.Cost/3}).ToArray()};
Check(MultiProducer.Discover(fractional,plan,ct)!.Receipt.Objective==Q.Of(1,3),"fractional");
Check(MultiProducer.Discover(m,BlockProducer.Discover(m,100,ct)!,ct) is null,"no masters");
using(var c=new CancellationTokenSource()){c.Cancel();try{MultiProducer.Discover(m,plan,c.Token);throw new Exception("cancel");}catch(OperationCanceledException){}}
var eight=Fixture(24,0,0);
eight=eight with{Rows=eight.Rows.Take(24).Concat(Enumerable.Range(0,8).Select(h=>new LinearRow("master"+h,null,1,Enumerable.Range(0,24).Where(i=>i%8==h).Select(i=>(2*i,(Q)1)).ToArray()))).ToArray()};
var eightPlan=BlockProducer.Discover(eight,2,ct)!;
var eightResult=MultiProducer.Discover(eight,eightPlan,ct)!;
Check(eightResult.Receipt.Status=="ProvenOptimal"&&eightResult.Receipt.Objective==-33,"eight masters");
var nine=eight with{Rows=eight.Rows.Append(eight.Rows[^1] with{Name="ninth"}).ToArray()};
Check(MultiProducer.Discover(nine,BlockProducer.Discover(nine,2,ct)!,ct) is null,"nine masters declined");
var lower=m with{Rows=m.Rows.Select((r,i)=>i>=8?r with{Lower=2,Upper=null}:r).ToArray(),Variables=m.Variables.Select(v=>v with{Cost=-v.Cost}).ToArray()};
Check(MultiProducer.Discover(lower,plan,ct)!.Receipt.Objective==27,"lower-only master");
var invalid=m with{Rows=m.Rows.Append(new LinearRow("bad",null,0,[(0,1),(0,2)])).ToArray()};
Check(MultiProducer.Discover(invalid,plan,ct) is null,"invalid model");
var badOwner=(int[])plan.RowOwner.Clone();badOwner[^1]=0;
Check(MultiProducer.Discover(m,plan with{RowOwner=badOwner},ct) is null,"wrong ownership");
var capped=Fixture(160,40,40,costs:Enumerable.Range(1,160).Select(x=>-x).ToArray());
var cap=MultiProducer.Discover(capped,BlockProducer.Discover(capped,2,ct)!,ct)!;
Check(cap.Truncated&&cap.Receipt.Bound>=cap.ZeroBound,"truncated candidate pool");
var rng=new Random(12012026);int improved=0,optimal=0,feasible=0,baseOptimal=0,baseFeasible=0;
for(int t=0;t<1000;t++)
{
    int n=4+rng.Next(4);var w1=Enumerable.Range(0,n).Select(_=>rng.Next(1,8)).ToArray();var w2=Enumerable.Range(0,n).Select(_=>rng.Next(1,8)).ToArray();var costs=Enumerable.Range(0,n).Select(_=>rng.Next(-15,5)).ToArray();
    var z=Fixture(n,rng.Next(1,w1.Sum()+1),rng.Next(1,w2.Sum()+1),costs,w1,w2) with{Maximize=t%2==0,Offset=rng.Next(-9,10)};
    if(z.Maximize)z=z with{Variables=z.Variables.Select(v=>v with{Cost=-v.Cost}).ToArray()};
    var p=BlockProducer.Discover(z,2,ct)!;var baseline=BlockBound.Evaluate(z,p,new Q[z.Rows.Length],ct);var s=MultiProducer.Discover(z,p,ct)!;Q? exact=null;
    for(int mask=0;mask<(1<<n);mask++)
    {
        var x=new Q[2*n];for(int j=0;j<n;j++){x[2*j]=(mask>>j)&1;x[2*j+1]=1-x[2*j];}
        var o=ExactLinear.Check(z,x,null);if(o.Status==Verdict.VerifiedFeasible&&(exact is null||(z.Maximize?o.Objective>exact:o.Objective<exact)))exact=o.Objective;
    }
    Check(exact is not null&&s.Receipt.Bound is {} b&&(z.Maximize?b>=exact:b<=exact),"oracle bound");
    Check(z.Maximize?s.Receipt.Bound<=baseline.Bound:s.Receipt.Bound>=baseline.Bound,"not weaker");
    if(s.Receipt.Bound!=baseline.Bound)improved++;
    if(baseline.Status=="ProvenOptimal")baseOptimal++;if(baseline.Objective is not null)baseFeasible++;
    if(s.Receipt.Objective is {} primal){Check(z.Maximize?primal<=exact:primal>=exact,"oracle primal");feasible++;}
    if(s.Receipt.Status=="ProvenOptimal"){Check(s.Receipt.Objective==exact,"oracle optimum");optimal++;}
}
Console.WriteLine($"models=1000; improved_bounds={improved}; zero_optimal={baseOptimal}; search_optimal={optimal}; zero_feasible={baseFeasible}; search_feasible={feasible}; targeted_checks=18; PASS");
foreach(int n in new[]{100,1000,10000,20000})
{
    var z=Fixture(n,n/4,n/4);var p=BlockProducer.Discover(z,2,ct)!;
    var sw=Stopwatch.StartNew();var baseline=BlockBound.Evaluate(z,p,new Q[z.Rows.Length],ct);double baseMs=sw.Elapsed.TotalMilliseconds;
    sw.Restart();var s=MultiProducer.Discover(z,p,ct)!;double ms=sw.Elapsed.TotalMilliseconds;
    Check(baseline.Status=="BoundOnly"&&s.Receipt.Status=="ProvenOptimal"&&s.Receipt.Objective==7-5*(n/2),"scale");
    Console.WriteLine($"blocks={n}; vars={2*n}; rows={n+2}; nnz={3*n}; zero_bound={baseline.Bound}; bound={s.Receipt.Bound}; objective={s.Receipt.Objective}; evaluations={s.Evaluations}; sweeps={s.Sweeps}; repairs={s.Repairs}; work={s.Work}; baseline_ms={baseMs:F2}; search_ms={ms:F2}");
}
