using AdvancedResearch.Blocks;
using AdvancedResearch.Search;
using AdvancedResearch.Dominance;
using IndustrialGeneralMath;
using WowDi.Research.Sparse;
using System.Diagnostics;
static void Check(bool ok,string name){if(!ok)throw new Exception(name);}
static LinearModel Fixture(int blocks,int cap,int[]? cost=null,int[]? weight=null)
{
    var v=new Variable[2*blocks];var rows=new List<LinearRow>();
    for(int i=0;i<blocks;i++){int j=2*i;v[j]=new("x"+j,0,1,true,cost?[i]??-5);v[j+1]=new("x"+(j+1),0,1,true,0);rows.Add(new("local"+i,1,1,[(j,1),(j+1,1)]));}
    rows.Add(new("master",null,cap,Enumerable.Range(0,blocks).Select(i=>(2*i,(Q)(weight?[i]??1))).ToArray()));
    return new(false,7,v,rows.ToArray());
}
var ct=CancellationToken.None;var m=Fixture(4,2);var p=BlockProducer.Discover(m,2,ct)!;
var r=SearchProducer.Discover(m,p,ct)!;
Check(r.Receipt.Status=="ProvenOptimal"&&r.ZeroBound==-13&&r.Receipt.Bound==-3&&r.Receipt.Objective==-3&&r.Repairs>0,"tight bound and repair");
if((args.Length==2&&args[0]=="--export")||(args.Length==3&&args[0]=="--export-scale"))
{
    var fixture=args[0]=="--export-scale"?Fixture(int.Parse(args[2]),int.Parse(args[2])/2):m;
    var result=SearchProducer.Discover(fixture,BlockProducer.Discover(fixture,2,ct)!,ct)!;
    Directory.CreateDirectory(args[1]);var bytes=ProofWire.Encode(ProofWire.From(fixture,"synthetic-tenant","lagrangian-source","r1"));var hash=ProofWire.Hash(bytes);
    File.WriteAllBytes(Path.Combine(args[1],"model.json"),bytes);
    File.WriteAllBytes(Path.Combine(args[1],"proof.json"),ProofWire.Encode(new SearchWire("aai-search/1",hash,result.Certificate.Plan,result.Certificate.Multipliers.Select(x=>x.ToString()).ToArray(),result.Certificate.Point?.Select(x=>x.ToString()).ToArray())));
    File.WriteAllText(Path.Combine(args[1],"source.sha256"),hash);return;
}
Check(SearchProof.Verify(m,r.Certificate with{Point=new Q[8]},ct) is null,"invalid repaired primal");
Check(SearchProof.Verify(m,r.Certificate with{Multipliers=[1,0,0,0,-5]},ct) is null,"local multiplier");
var max=m with{Maximize=true,Variables=m.Variables.Select(v=>v with{Cost=-v.Cost}).ToArray()};
var mr=SearchProducer.Discover(max,p,ct)!;Check(mr.Receipt.Status=="ProvenOptimal"&&mr.ZeroBound==27&&mr.Receipt.Objective==17,"maximize");
var eq=m with{Rows=m.Rows.Select((x,i)=>i==4?x with{Lower=2}:x).ToArray()};
Check(SearchProducer.Discover(eq,p,ct)!.Receipt.Status=="ProvenOptimal","equality master");
var low=m with{Rows=m.Rows.Select((x,i)=>i==4?x with{Lower=2,Upper=null}:x).ToArray(),Variables=m.Variables.Select(v=>v with{Cost=-v.Cost}).ToArray()};
Check(SearchProducer.Discover(low,p,ct)!.Receipt.Status=="ProvenOptimal","lower master");
Check(SearchProducer.Discover(m with{Variables=m.Variables.Select((v,j)=>j==0?v with{Integer=false}:v).ToArray()},p,ct) is null,"continuous declined");
Check(SearchProducer.Discover(m,BlockProducer.Discover(m,100,ct)!,ct) is null,"no master");
Check(SearchProducer.Discover(m,p with{RowOwner=[0,1,2,3,0]},ct) is null,"bad partition");
Check(SearchProof.Verify(m,r.Certificate with{Point=null},ct)?.Status=="BoundOnly","bound without primal");
using(var c=new CancellationTokenSource()){c.Cancel();try{SearchProducer.Discover(m,p,c.Token);throw new Exception("cancel");}catch(OperationCanceledException){}}
var impossible=Fixture(4,1,weight:[2,2,2,2]);
impossible=impossible with{Rows=impossible.Rows.Select((x,i)=>i==4?x with{Lower=1}:x).ToArray()};
var ir=SearchProducer.Discover(impossible,BlockProducer.Discover(impossible,2,ct)!,ct)!;
Check(ir.Receipt.Status=="BoundOnly"&&ir.Certificate.Point is null,"failed repair not infeasibility");
var twice=m with{Rows=m.Rows.Append(new LinearRow("another-master",null,3,m.Rows[^1].Terms)).ToArray()};
Check(SearchProducer.Discover(twice,BlockProducer.Discover(twice,2,ct)!,ct) is null,"multiple masters declined");
var capped=Fixture(200,100,cost:Enumerable.Range(1,200).Select(x=>-x).ToArray());
var cr=SearchProducer.Discover(capped,BlockProducer.Discover(capped,2,ct)!,ct)!;
Check(cr.Candidates==128&&!cr.BreakpointsComplete&&cr.Receipt.Bound>=cr.ZeroBound,"truncated candidates still certified");
var fractional=m with{Variables=m.Variables.Select(v=>v with{Cost=v.Cost/3}).ToArray()};
var fr=SearchProducer.Discover(fractional,p,ct)!;
Check(fr.Receipt.Status=="ProvenOptimal"&&fr.Receipt.Bound==Q.Of(11,3),"exact fractional multiplier");
Check(SearchProof.Verify(m,r.Certificate with{Multipliers=[0,0,0,0,5]},ct) is null,"wrong infinite side");
var rng=new Random(20261207);int checks=0,improved=0,opt=0,baseOpt=0,feas=0,baseFeas=0;
for(int t=0;t<1000;t++)
{
    int n=4+rng.Next(4);var weights=Enumerable.Range(0,n).Select(_=>rng.Next(1,8)).ToArray();var costs=Enumerable.Range(0,n).Select(_=>rng.Next(-15,5)).ToArray();
    var z=Fixture(n,rng.Next(1,weights.Sum()+1),costs,weights) with{Maximize=t%2==0,Offset=rng.Next(-9,10)};
    if(z.Maximize)z=z with{Variables=z.Variables.Select(v=>v with{Cost=-v.Cost}).ToArray()};
    var plan=BlockProducer.Discover(z,2,ct)!;var baseline=BlockBound.Evaluate(z,plan,new Q[z.Rows.Length],ct);
    var search=SearchProducer.Discover(z,plan,ct)!;Q? exact=null;
    for(int mask=0;mask<(1<<n);mask++)
    {
        var x=new Q[2*n];for(int j=0;j<n;j++){x[2*j]=(mask>>j)&1;x[2*j+1]=1-x[2*j];}
        var o=ExactLinear.Check(z,x,null);
        if(o.Status==Verdict.VerifiedFeasible&&(exact is null||(z.Maximize?o.Objective>exact:o.Objective<exact)))exact=o.Objective;
    }
    Check(exact is not null&&search.Receipt.Bound is {} b&&(z.Maximize?b>=exact:b<=exact),"exact bound oracle");
    Check(z.Maximize?search.Receipt.Bound<=baseline.Bound:search.Receipt.Bound>=baseline.Bound,"not weaker");
    if(search.Receipt.Bound!=baseline.Bound)improved++;
    if(baseline.Status=="ProvenOptimal")baseOpt++;
    if(baseline.Objective is not null)baseFeas++;
    if(search.Receipt.Objective is {} primal){Check(z.Maximize?primal<=exact:primal>=exact,"primal oracle");feas++;}
    if(search.Receipt.Status=="ProvenOptimal"){Check(search.Receipt.Objective==exact,"optimal oracle");opt++;}
    checks++;
}
Console.WriteLine($"models={checks}; improved_bounds={improved}; zero_optimal={baseOpt}; search_optimal={opt}; zero_feasible={baseFeas}; search_feasible={feas}; targeted_checks=16; PASS");
foreach(int n in new[]{100,1000,10000,30000})
{
    var z=Fixture(n,n/2);var plan=BlockProducer.Discover(z,2,ct)!;var sw=Stopwatch.StartNew();var baseline=BlockBound.Evaluate(z,plan,new Q[z.Rows.Length],ct);var baselineMs=sw.Elapsed.TotalMilliseconds;
    sw.Restart();var search=SearchProducer.Discover(z,plan,ct)!;var searchMs=sw.Elapsed.TotalMilliseconds;
    Check(baseline.Status=="BoundOnly"&&search.Receipt.Status=="ProvenOptimal"&&search.Receipt.Bound==7-5*(n/2),"nontrivial scale");
    Console.WriteLine($"blocks={n}; vars={2*n}; rows={n+1}; nnz={3*n}; zero_bound={baseline.Bound}; bound={search.Receipt.Bound}; objective={search.Receipt.Objective}; candidates={search.Candidates}; repairs={search.Repairs}; work={search.Work}; baseline_ms={baselineMs:F2}; search_ms={searchMs:F2}");
}
