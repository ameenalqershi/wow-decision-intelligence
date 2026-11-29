using System.Text.Json;
// Strict improvement exclusion is NOT used: retain every optimum, including tied incumbents.
internal record GapFixCertificate(string Digest,GapUpperCertificate Bound,long[] Incumbent,long Lower,int[] Excluded);
internal static class GapReducedCost
{
    internal static GapFixCertificate Produce(IntegralMatrix m,GapUpperCertificate bound,long[] incumbent){
        long lower=MatrixAdmission.Value(m,incumbent);GapUpperVerifier.Verify(m,bound);
        int r=bound.Resources,t=bound.Tasks;const long D=GapUpperVerifier.D;
        var reduced=new Int128[m.N];var maxima=new Int128[t];Int128 upper=0;
        for(int i=0;i<r;i++){
            var row=m.Rows[i];long l=bound.Multipliers[i];upper+=(Int128)l*row.U;
            for(int j=0;j<t;j++)reduced[i*t+j]=(Int128)D*m.Cost[i*t+j];
            for(int k=0;k<row.Index.Length;k++)reduced[row.Index[k]]-=(Int128)l*row.Coeff[k];
        }
        for(int j=0;j<t;j++){
            for(int i=0;i<r;i++)maxima[j]=Int128.Max(maxima[j],reduced[i*t+j]);
            upper+=maxima[j];
        }
        var excluded=new List<int>();
        for(int k=0;k<m.N;k++)if(upper-maxima[k%t]+reduced[k]<(Int128)D*lower)excluded.Add(k);
        return new(bound.Digest,bound,incumbent.ToArray(),lower,excluded.ToArray());
    }
    // Independently reconstruct exact conditional bound from original sparse rows.
    internal static void Verify(IntegralMatrix m,GapFixCertificate p){
        GapUpperVerifier.Verify(m,p.Bound);
        if(p.Digest!=MatrixAdmission.Digest(m)||MatrixAdmission.Value(m,p.Incumbent)!=p.Lower||p.Lower>p.Bound.Upper)throw new Exception("incumbent");
        int r=p.Bound.Resources,t=p.Bound.Tasks;const long D=GapUpperVerifier.D;
        var z=new Int128[t];var q=new Int128[m.N];Int128 budget=0;
        for(int i=0;i<r;i++){
            var row=m.Rows[i];var load=new Dictionary<int,long>();for(int k=0;k<row.Index.Length;k++)load.Add(row.Index[k],row.Coeff[k]);
            long l=p.Bound.Multipliers[i];budget+=(Int128)row.U*l;
            for(int j=0;j<t;j++){
                int k=i*t+j;q[k]=(Int128)m.Cost[k]*D-(Int128)load.GetValueOrDefault(k)*l;
                z[j]=Int128.Max(z[j],q[k]);
            }
        }
        Int128 total=budget;foreach(var a in z)total+=a;
        if(p.Excluded.Length>m.N)throw new Exception("exclusion count");
        int previous=-1;
        foreach(int k in p.Excluded){
            if(k<=previous||k>=m.N||p.Incumbent[k]!=0||total-z[k%t]+q[k]>=(Int128)p.Lower*D)throw new Exception("unsafe exclusion");
            previous=k;
        }
    }
    internal static void Audit(){
        int cases=0,improved=0,closed=0,excludedCases=0,excluded=0,rejected=0,optimalVectors=0;long masks=0;
        for(int h=0;h<192;h++){
            var rng=new Random(3600101+h);int r=2,t=4,n=r*t;var rows=new List<WeightedRow>();
            for(int i=0;i<r;i++){
                var a=Enumerable.Range(0,t).Select(_=>(long)rng.Next(0,10)).ToArray();var idx=Enumerable.Range(0,t).Where(j=>a[j]!=0).ToArray();
                rows.Add(new(idx.Select(j=>i*t+j).ToArray(),idx.Select(j=>a[j]).ToArray(),0,h%8==0?0:rng.Next(2,16)));
            }
            for(int j=0;j<t;j++)rows.Add(new([j,t+j],[1,1],0,1));
            var m=new IntegralMatrix(n,new long[n],Enumerable.Repeat(1L,n).ToArray(),Enumerable.Range(0,n).Select(_=>(long)(h%8==1?1:rng.Next(0,30))).ToArray(),0,"max",rows.ToArray());
            var old=GapBound.Produce(m,r,t);var (bound,_,_)=GapLpBound.Produce(m,r,t,old);
            var greedy=GapPrimal.Construct(m,r,t,bound,false);var repair=GapPrimal.Construct(m,r,t,bound,true);
            long gl=MatrixAdmission.Value(m,greedy),rl=MatrixAdmission.Value(m,repair);
            if(rl<gl)throw new Exception("repair lost objective");
            var p=Produce(m,bound,repair);Verify(m,p);
            long best=-1;var opts=new List<long[]>();
            for(int mask=0;mask<1<<n;mask++){
                masks++;var x=Enumerable.Range(0,n).Select(i=>(long)((mask>>i)&1)).ToArray();
                if(rows.Any(row=>row.Index.Select((i,k)=>row.Coeff[k]*x[i]).Sum()>row.U))continue;
                long v=MatrixAdmission.Value(m,x);if(v>best){best=v;opts.Clear();}if(v==best)opts.Add(x);
            }
            if(best<rl||best>bound.Upper||opts.Any(x=>p.Excluded.Any(k=>x[k]!=0)))throw new Exception("exhaustive counterexample");
            if(rl>gl)improved++;if(rl==bound.Upper){closed++;if(rl!=best)throw new Exception("closure");}
            if(p.Excluded.Length>0)excludedCases++;excluded+=p.Excluded.Length;optimalVectors+=opts.Count;cases++;
            void Reject(GapFixCertificate bad){bool ok=false;try{Verify(m,bad);}catch{ok=true;}if(!ok)throw new Exception("forgery");rejected++;}
            Reject(p with{Lower=p.Lower+1});Reject(p with{Digest="wrong"});Reject(p with{Excluded=[n]});
            int occupied=Array.FindIndex(repair,v=>v==1);if(occupied>=0)Reject(p with{Excluded=[occupied]});
            Console.WriteLine(JsonSerializer.Serialize(new{kind="case",h,m,greedy,repair,p,best,optimalVectors=opts.Count},CertifiedQuotient.Json));
        }
        // Boundary: equality is not sufficient for exclusion.
        var tie=new IntegralMatrix(2,[0,0],[1,1],[1,1],0,"max",[new([0],[1],0,1),new([1],[1],0,1),new([0,1],[1,1],0,1)]);
        var b=GapBound.Produce(tie,2,1);var cert=Produce(tie,b,[1,0]);Verify(tie,cert);
        bool tieRejected=false;try{Verify(tie,cert with{Excluded=[1]});}catch{tieRejected=true;}
        if(!tieRejected||cert.Excluded.Length!=0)throw new Exception("tie");
        Console.WriteLine(JsonSerializer.Serialize(new{kind="summary",cases,masks,improved,closed,excludedCases,excluded,optimalVectors,rejected,tieRejected,valid=true}));
    }
}
