using System.Diagnostics;
using System.Numerics;
using IndustrialGeneralMath;
using WowDi.Research.Sparse;
using AdvancedResearch.Span;
using AdvancedResearch.FractionFree;
using AdvancedResearch.Dominance;
static void Check(bool b,string label){if(!b)throw new Exception(label);}
static LinearRow Eq(string name,Q rhs,params (int,Q)[] terms)=>new(name,rhs,rhs,terms);
static LinearModel Model(Q[,] a,Q[] rhs)
{
    int m=a.GetLength(0),n=a.GetLength(1);
    var vars=Enumerable.Range(0,n).Select(i=>new Variable("x"+i,-2,2,i%2==0,1)).ToArray();
    var rows=Enumerable.Range(0,m).Select(i=>Eq("r"+i,rhs[i],Enumerable.Range(0,n).Where(j=>a[i,j]!=0).Select(j=>(j,a[i,j])).ToArray())).ToArray();
    return new(false,0,vars,rows);
}
static int Rank(Q[,] input)
{
    var a=(Q[,])input.Clone();int m=a.GetLength(0),n=a.GetLength(1),r=0;
    for(int j=0;j<n&&r<m;j++)
    {
        int k=r;while(k<m&&a[k,j]==0)k++;if(k==m)continue;
        for(int c=0;c<n;c++)(a[r,c],a[k,c])=(a[k,c],a[r,c]);
        for(int i=r+1;i<m;i++){Q f=a[i,j]/a[r,j];for(int c=j;c<n;c++)a[i,c]-=f*a[r,c];}
        r++;
    }
    return r;
}
var ct=CancellationToken.None;
var a=Model(new Q[,]{{1,1,0},{0,1,1},{2,-1,-3}},[1,0,2]);
var r=BareissProducer.Discover(a,ct);
Check(r.Plan.Reductions.Length==1&&r.Plan.Contradiction is null&&SpanProof.Verify(a,r.Plan,ct),"dependency");
if(args.Length==2&&args[0]=="--export")
{
    Directory.CreateDirectory(args[1]);var bytes=ProofWire.Encode(ProofWire.From(a,"synthetic-tenant","bareiss-source","r1"));var hash=ProofWire.Hash(bytes);
    File.WriteAllBytes(Path.Combine(args[1],"model.json"),bytes);File.WriteAllBytes(Path.Combine(args[1],"proof.json"),ProofWire.Encode(SpanWire.From(hash,r.Plan,null)));
    File.WriteAllText(Path.Combine(args[1],"source.sha256"),hash);return;
}
Check(!SpanProof.Verify(a,new([new(2,[(0,3),(1,-3)])]),ct),"tamper");
var bad=a with{Rows=[a.Rows[0],a.Rows[1],a.Rows[2] with{Lower=3,Upper=3}]};
var conflict=BareissProducer.Discover(bad,ct).Plan;
Check(conflict.Contradiction is not null&&SpanProof.Verify(bad,conflict,ct),"RHS conflict");
Check(!SpanProof.Verify(a,conflict,ct),"false contradiction");
var frac=Model(new Q[,]{{0,Q.Of(1,3),1},{Q.Of(-1,2),1,0},{-1,Q.Of(7,3),1}},[Q.Of(1,7),2,Q.Of(29,7)]);
Check(BareissProducer.Discover(frac,ct).Plan.Reductions.Length==1,"rational LCM and row pivot");
var zero=Model(new Q[,]{{0,0},{0,0}},[0,1]);
Check(BareissProducer.Discover(zero,ct).Plan.Contradiction is not null,"zero equation");
var mixed=a with{Rows=[a.Rows[0],a.Rows[1] with{Upper=null},a.Rows[2]]};
Check(BareissProducer.Discover(mixed,ct).Plan.Reductions.Length==0,"inequality not used");
var big=Q.Of(BigInteger.One<<4095,1);
var wide=Model(new Q[,]{{Q.Of(1,BigInteger.One<<4095),big},{1,1}},[0,0]);
Check(BareissProducer.Discover(wide,ct).Skipped==1,"bit budget decline");
var connected=new Q[129,1];for(int i=0;i<129;i++)connected[i,0]=1;
Check(BareissProducer.Discover(Model(connected,new Q[129]),ct).Skipped==1,"block cap");
using(var cancel=new CancellationTokenSource()){cancel.Cancel();try{BareissProducer.Discover(a,cancel.Token);throw new Exception("cancel");}catch(OperationCanceledException){}}
Check(BareissProducer.Discover(a with{Rows=[a.Rows[0] with{Terms=[(0,1),(0,2)]}]},ct).Plan.Reductions.Length==0,"malformed support");
var pivot=Model(new Q[,]{{2,0,1},{0,3,1},{4,6,4}},[2,3,10]);
Check(BareissProducer.Discover(pivot,ct).Plan.Reductions.Length==1,"zero-factor rescale");
var separate=Model(new Q[,]{{1,0,0},{2,0,0},{0,Q.Of(1,BigInteger.One<<4095),big},{0,1,1}},[1,2,0,0]);
var partial=BareissProducer.Discover(separate,ct);
Check(partial.Skipped==1&&partial.Plan.Reductions.Length==1&&SpanProof.Verify(separate,partial.Plan,ct),"atomic skipped block");
var neg=Model(new Q[,]{{-2,1,0},{0,-3,1},{-4,11,-3}},[1,2,-4]);
Check(BareissProducer.Discover(neg,ct).Plan.Reductions.Length==1,"negative pivots");
var unconnected=Model(new Q[,]{{1,0},{0,1},{0,0}},[0,0,0]);
Check(BareissProducer.Discover(unconnected,ct).Plan.Reductions.Length==1,"zero tautology");
var rng=new Random(20261205);int oracle=0,conflicts=0;
for(int t=0;t<2200;t++)
{
    int m=rng.Next(1,10),n=rng.Next(1,10);var q=new Q[m,n];var b=new Q[m];var x=new Q[n];
    for(int j=0;j<n;j++)x[j]=Q.Of(rng.Next(-4,5),2);
    for(int i=0;i<m;i++)for(int j=0;j<n;j++)if(rng.Next(3)!=0)q[i,j]=Q.Of(rng.Next(-8,9),rng.Next(1,10));
    if(t%2==0&&m>2)for(int j=0;j<n;j++)q[m-1,j]=2*q[0,j]-3*q[1,j];
    for(int i=0;i<m;i++)for(int j=0;j<n;j++)b[i]+=q[i,j]*x[j];
    var model=Model(q,b);var result=BareissProducer.Discover(model,ct);
    Check(result.Skipped==0&&result.Plan.Contradiction is null&&SpanProof.Verify(model,result.Plan,ct),"oracle proof");
    Check(m-result.Plan.Reductions.Length==Rank(q),"dense exact rank oracle");oracle++;
    if(t%2==0&&m>2)
    {
        b[m-1]+=1;var invalid=Model(q,b);var proof=BareissProducer.Discover(invalid,ct).Plan;
        Check(proof.Contradiction is not null&&SpanProof.Verify(invalid,proof,ct),"oracle contradiction");
        var w=proof.Contradiction!;var y=new Q[m];y[w.Removed]=1;foreach(var (i,k) in w.Terms)y[i]=-k;
        if(ExactLinear.Infeasible(invalid,y).Status!=Verdict.ProvenInfeasible)for(int i=0;i<m;i++)y[i]=-y[i];
        Check(ExactLinear.Infeasible(invalid,y).Status==Verdict.ProvenInfeasible,"independent Farkas");conflicts++;
    }
}
Console.WriteLine($"rank_oracle_checks={oracle}; independent_farkas={conflicts}; targeted_checks=15; PASS");
static void Measure(string profile,LinearModel m,int expected,CancellationToken ct,bool reverse)
{
    BareissResult bf;SpanPlan qr;double bareiss,rational;var sw=Stopwatch.StartNew();
    if(reverse){qr=SpanProducer.Discover(m,ct);rational=sw.Elapsed.TotalMilliseconds;sw.Restart();bf=BareissProducer.Discover(m,ct);bareiss=sw.Elapsed.TotalMilliseconds;}
    else{bf=BareissProducer.Discover(m,ct);bareiss=sw.Elapsed.TotalMilliseconds;sw.Restart();qr=SpanProducer.Discover(m,ct);rational=sw.Elapsed.TotalMilliseconds;}
    Check(bf.Plan.Reductions.Length==expected&&qr.Reductions.Length==expected&&bf.Skipped==0&&bf.Plan.Contradiction is null&&qr.Contradiction is null,"A/B "+profile);
    Console.WriteLine($"profile={profile}; rows={m.Rows.Length}; vars={m.Variables.Length}; nnz={m.Rows.Sum(r=>r.Terms.Length)}; removed={expected}; order={(reverse?"rational-first":"bareiss-first")}; bareiss_ms={bareiss:F2}; rational_ms={rational:F2}; blocks={bf.Blocks}; updates={bf.Updates}; exact_divisions={bf.ExactDivisions}; peak_stored_bits={bf.PeakStoredBits}; peak_intermediate_bits={bf.PeakIntermediateBits}; peak_block_entries={bf.PeakBlockEntries}");
}
bool reverse=args.Contains("--reverse");
_=SpanProducer.Discover(a,ct);_=BareissProducer.Discover(a,ct);
foreach(int blocks in new[]{100,1000,10000,30000})
{
    var rows=new LinearRow[blocks*3];var variables=new Variable[blocks*3];
    for(int i=0;i<blocks;i++)
    {
        int j=i*3;for(int h=0;h<3;h++)variables[j+h]=new("x"+(j+h),-2,2,h%2==0,1);
        rows[j]=Eq("a"+i,1,(j,1),(j+1,1));rows[j+1]=Eq("b"+i,0,(j+1,1),(j+2,1));rows[j+2]=Eq("c"+i,2,(j,2),(j+1,-1),(j+2,-3));
    }
    Measure("blocks"+blocks,new(false,0,variables,rows),blocks,ct,reverse);
}
foreach(int n in new[]{12,24,48,80})
{
    // Known full column rank: strict diagonal dominance; add one exact dependent equation.
    var q=new Q[n+1,n];var b=new Q[n+1];
    for(int i=0;i<n;i++)for(int j=0;j<n;j++)q[i,j]=i==j?1000:rng.Next(-8,9);
    for(int j=0;j<n;j++)q[n,j]=2*q[0,j]-3*q[1,j];
    Measure("dense"+n,Model(q,b),1,ct,reverse);
}
