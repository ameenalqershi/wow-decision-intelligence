using AdvancedResearch.Rank;
using WowDi.Research.Sparse;
using System.Diagnostics;
static void Check(bool b,string label){if(!b)throw new Exception(label);}
static SparseMatrix Matrix(Q[,] a)
{
    var rows=new (int,Q)[a.GetLength(0)][];
    for(int i=0;i<rows.Length;i++)
        rows[i]=Enumerable.Range(0,a.GetLength(1)).Where(j=>a[i,j]!=0).Select(j=>(j,a[i,j])).ToArray();
    return new(a.GetLength(1),rows);
}
// independent dense exact rational oracle, only for small models
static int Exact(Q[,] input)
{
    var a=(Q[,])input.Clone();int m=a.GetLength(0),n=a.GetLength(1),r=0;
    for(int j=0;j<n&&r<m;j++)
    {
        int k=r;while(k<m&&a[k,j]==0)k++;if(k==m)continue;
        for(int c=0;c<n;c++)(a[r,c],a[k,c])=(a[k,c],a[r,c]);
        for(int i=r+1;i<m;i++)
        {
            Q f=a[i,j]/a[r,j];for(int c=j;c<n;c++)a[i,c]-=f*a[r,c];
        }
        r++;
    }
    return r;
}
var ct=CancellationToken.None;
var a=Matrix(new Q[,]{{101,0},{0,1}});
var w=RankProducer.Discover(a,101,ct)!;
Check(RankVerifier.Verify(a,w,ct)==new RankReceipt(1,2,false),"unlucky prime cannot claim exact");
Check(RankVerifier.Verify(a,RankProducer.Discover(a,103,ct)!,ct)==new RankReceipt(2,2,true),"second prime exact");
var rational=Matrix(new Q[,]{{Q.Of(1,101),0},{0,1}});
Check(RankVerifier.Verify(rational,RankProducer.Discover(rational,101,ct)!,ct)==new RankReceipt(1,2,false),"bad denominator skips row");
Check(RankVerifier.Verify(rational,new(101,[0,1],[0,1]),ct) is null,"bad denominator refused");
Check(RankVerifier.Verify(a,new(101,[0,1],[0,1]),ct) is null,"singular minor refused");
Check(RankVerifier.Verify(a,new(103,[0,0],[0,1]),ct) is null,"duplicate row");
Check(RankVerifier.Verify(a,new(103,[0,1],[0,0]),ct) is null,"duplicate column");
Check(RankVerifier.Verify(a,new(103,[0,2],[0,1]),ct) is null,"invalid index");
Check(RankVerifier.Verify(a,new(100,[0,1],[0,1]),ct) is null,"composite modulus");
Check(RankProducer.Discover(new(2,[[(0,1),(0,2)]]),103,ct) is null,"malformed sparse support");
Check(RankProducer.Discover(new(100001,[]),103,ct) is null,"budget dimensions");
Check(RankVerifier.Verify(Matrix(new Q[3,4]),new(101,[],[]),ct)==new RankReceipt(0,0,true),"zero matrix");
var changed=Matrix(new Q[,]{{0,0},{0,1}});
Check(RankVerifier.Verify(changed,new(103,[0,1],[0,1]),ct) is null,"changed matrix invalidates minor");
using(var c=new CancellationTokenSource()){c.Cancel();try{RankProducer.Discover(a,101,c.Token);throw new Exception("cancel");}catch(OperationCanceledException){}}
var deficient=Matrix(new Q[,]{{1,0,0},{2,0,0},{0,1,1}});
var dp=RankProducer.Discover(deficient,103,ct)!;
Check(dp.Cover is not null&&RankVerifier.Verify(deficient,dp,ct)==new RankReceipt(2,2,true),"structural cover closes gap");
Check(RankVerifier.Verify(deficient,dp with{Cover=new([], [0])},ct) is null,"uncovered nonzero");
Check(RankVerifier.Verify(deficient,dp with{Cover=new([2,2], [0])},ct) is null,"duplicate cover row");
Check(RankVerifier.Verify(deficient,dp with{Cover=new([2], [3])},ct) is null,"invalid cover column");
var badPrimeSupport=Matrix(new Q[,]{{101,0},{0,1}});
Check(RankVerifier.Verify(badPrimeSupport,new(101,[1],[1],new([], [1])),ct) is null,"exact support not modular support");
var rng=new Random(20261203);int exactCount=0,checks=0;
for(int t=0;t<2500;t++)
{
    int m=rng.Next(1,9),n=rng.Next(1,9);var q=new Q[m,n];
    for(int i=0;i<m;i++)for(int j=0;j<n;j++)if(rng.Next(4)!=0)q[i,j]=Q.Of(rng.Next(-6,7),rng.Next(1,9));
    if(t%3==0&&m>1)for(int j=0;j<n;j++)q[m-1,j]=q[0,j]*2;
    int expected=Exact(q);var matrix=Matrix(q);
    foreach(int p in new[]{101,103,65521,1000003})
    {
        var proof=RankProducer.Discover(matrix,p,ct)!;var result=RankVerifier.Verify(matrix,proof,ct);
        Check(result is not null&&result.Lower<=expected&&expected<=result.Upper&&(!result.Exact||result.Lower==expected),"oracle rank bounds");
        if(result!.Exact)exactCount++;checks++;
    }
}
Console.WriteLine($"oracle_checks={checks}; exact_receipts={exactCount}; models=2500; targeted_checks=19; PASS");
foreach(int n in new[]{1000,10000,100000})
{
    // Sparse bidiagonal matrix, nonzero diagonal; 2n-1 nnz. No dense allocation.
    var rows=Enumerable.Range(0,n).Select(i=>i+1<n?new (int,Q)[]{(i,1),(i+1,2)}:[(i,(Q)1)]).ToArray();
    var matrix=new SparseMatrix(n,rows);var sw=Stopwatch.StartNew();
    var proof=RankProducer.Discover(matrix,65521,ct)!;double discovery=sw.Elapsed.TotalMilliseconds;
    sw.Restart();var receipt=RankVerifier.Verify(matrix,proof,ct);double verify=sw.Elapsed.TotalMilliseconds;
    Check(receipt==new RankReceipt(n,n,true),"sparse full rank");
    Console.WriteLine($"rows={n}; columns={n}; nnz={2*n-1}; rank={n}; discovery_ms={discovery:F2}; verification_ms={verify:F2}");
}
{
    int n=50000;var rows=new (int,Q)[n][];
    for(int i=0;i<n/2;i++)rows[i]=[(i/2,(Q)(i%2+1))];
    for(int i=n/2;i<n;i++)rows[i]=[(i,(Q)1)];
    var matrix=new SparseMatrix(n,rows);
    var sw=Stopwatch.StartNew();var proof=RankProducer.Discover(matrix,65521,ct)!;double discovery=sw.Elapsed.TotalMilliseconds;
    sw.Restart();var receipt=RankVerifier.Verify(matrix,proof,ct);double verify=sw.Elapsed.TotalMilliseconds;
    Check(receipt==new RankReceipt(37500,37500,true),"large deficient rank");
    Console.WriteLine($"rows={n}; columns={n}; nnz={n}; rank=37500; discovery_ms={discovery:F2}; verification_ms={verify:F2}; profile=deficient");
}
