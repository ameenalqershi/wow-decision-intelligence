using System.Diagnostics;
using System.Numerics;
using System.Text.Json;
using WowDi.Research.Decomposition;
using WowDi.Research.Sparse;
int p=int.Parse(args[0]); int t=20,r=2;
var clock=Stopwatch.StartNew();
var m=LotSizingData.Generate(p,t,r,42);
var result=LagrangianLotSizing.Run(m,200,1);
var v=m.Assignment(result.BestPlan);
var model=m.BuildModel();
var check=SparseVerifier.Check(model,v,1);
// Independently reconstruct original model semantics, without SparseVerifier or its row evaluator.
BigInteger objective=0; bool feasible=true;
var usage=new BigInteger[r,t];
for(int i=0;i<p;i++)
{
    long prior=0;
    for(int j=0;j<t;j++)
    {
        int k=3*(i*t+j);
        long x=v[k], stock=v[k+1], y=v[k+2];
        feasible &= x>=0 && x<=10000 && stock>=0 && y is 0 or 1 &&
                    (BigInteger)prior+x-stock==m.D[i,j] && x<=10000*y;
        objective+=(BigInteger)x*m.Unit[i,j]+(BigInteger)stock*m.Hold[i,j]+(BigInteger)y*m.Setup[i,j];
        for(int q=0;q<r;q++) usage[q,j]+=(BigInteger)m.A[i,q]*x+(BigInteger)m.B[i,q]*y;
        prior=stock;
    }
}
for(int q=0;q<r;q++)for(int j=0;j<t;j++)feasible &= usage[q,j]<=m.Cap[q,j];
bool agree=feasible && check.ExactFeasible && objective==result.UpperBound && check.Objective.N==objective && check.Objective.D==1;
var replayClock=Stopwatch.StartNew();
var independentNumerator=IndependentBound.Recompute(m,result.Multipliers,result.Denominator);
var boundMatches=independentNumerator==result.CertifiedBoundNumerator;
var flattened=result.Multipliers.Cast<long>().ToArray();
var invalid=(long[,])result.Multipliers.Clone();invalid[0,0]=-1;
bool tamperRejected=false;try{_=IndependentBound.Recompute(m,invalid,result.Denominator);}catch(ArgumentException){tamperRejected=true;}
var replaySeconds=replayClock.Elapsed.TotalSeconds;
File.WriteAllText(args[1],JsonSerializer.Serialize(new {seed=42,p,t,r,den=result.Denominator,multipliers=flattened,numerator=independentNumerator.ToString()}));
using(var raw=File.Create(args[1]+".plan.gz"))using(var gz=new System.IO.Compression.GZipStream(raw,System.IO.Compression.CompressionLevel.Optimal))using(var writer=new BinaryWriter(gz)){foreach(bool flag in result.BestPlan)writer.Write(flag);}
Console.WriteLine(JsonSerializer.Serialize(new {p,t,r,model.Columns,model.Rows,model.Nonzeros,incumbent=objective.ToString(),independentFeasible=feasible,agree,referenceBound=result.CertifiedBound,referenceCertificateFlag=result.CertificateValid,boundIndependentReplay=boundMatches,tamperRejected,replaySeconds,independentNumerator=independentNumerator.ToString(),gapReported=result.Gap,iterations=result.Iterations,wallSeconds=clock.Elapsed.TotalSeconds,peakRss=Process.GetCurrentProcess().PeakWorkingSet64}));
return agree&&boundMatches&&tamperRejected?0:1;
