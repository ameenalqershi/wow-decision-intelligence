using System.Diagnostics;
using System.Text.Json;
internal static class MatrixDivisibilityStudy
{
    internal static IntegralMatrix Model(int h,int seed,int n){
        int family=h%8;var rng=new Random(seed);
        if(family>=6)return MatrixAffineScaleStudy.RandomModel(seed,n,family==6?2:7);
        int[] primes=[2,3,5,7,11,13,17,19];int p=primes[(h/8)%8];
        int a=p<=13?p*p:p, rhs=p<=13?p:1;
        var lo=new long[n];var hi=Enumerable.Repeat(1L,n).ToArray();var rows=new List<WeightedRow>();
        switch(family){
            case 0: rows.Add(new([0],[a],rhs,rhs));break;
            case 1: rows.Add(new([0,1],[1,1],1,1));rows.Add(new([0,1],[a+1,1],1+rhs,1+rhs));break;
            case 2: lo[2]=hi[2]=1;rows.Add(new([0,1,2],[1,1,2],3,3));rows.Add(new([0,1,2],[a+1,1,3],4+rhs,4+rhs));break;
            case 3: rows.Add(new([0,1],[1,1],1,1));rows.Add(new([0,1],[a+1,1],1+a,1+a));break;
            case 4: rows.Add(new([0,1],[1,1],1,1));rows.Add(new([0,1],[24,1],2,2));break; // prime23 outside ring list
            case 5: rows.Add(new([0,1],[1,1],1,1));rows.Add(new([0,1],[1,1],2,2));break;
        }
        for(int j=3;j+1<n;j+=2)rows.Add(new([j,j+1],[1,1],1,1));
        return new(n,lo,hi,Enumerable.Range(0,n).Select(_=>(long)rng.Next(-5,6)).ToArray(),0,"max",rows.ToArray());
    }
    internal static void Run(bool audit){
        int cases=audit?1024:192,feasible=0,inf=0,rejected=0,oldCount=0,newCount=0,missed=0;long vectors=0;
        for(int h=0;h<cases;h++){
            int n=audit?6+h%3:h<96?24:48;var m=Model(h,(audit?4500101:4530101)+h,n);
            // Limit random controls at medium size to avoid expensive general affine enumeration.
            if(!audit&&h%8>=6)m=MatrixAffineScaleStudy.Structured(4530101+h,n,h%8);
            ModularConflict? old=null;DivisibilityConflict? next=null;double oldMs=0,newMs=0;int oldBytes=0,newBytes=0;
            for(int a=0;a<2;a++){
                long start=Stopwatch.GetTimestamp();
                if((a+h)%2==0){old=MatrixModular.Produce(m);if(old!=null)MatrixModular.Verify(m,old);oldBytes=JsonSerializer.SerializeToUtf8Bytes(new{m,old},CertifiedQuotient.Json).Length;oldMs=Stopwatch.GetElapsedTime(start).TotalMilliseconds;}
                else{next=MatrixDivisibility.Produce(m);if(next!=null)MatrixDivisibility.Verify(m,next);newBytes=JsonSerializer.SerializeToUtf8Bytes(new{m,next},CertifiedQuotient.Json).Length;newMs=Stopwatch.GetElapsedTime(start).TotalMilliseconds;}
            }
            if(old!=null&&next==null)throw new Exception("lost conflict");
            if(old!=null)oldCount++;if(next!=null)newCount++;
            bool? possible=null;
            if(audit){
                bool ok=false;var x=new long[n];
                void Visit(int j){
                    if(j<n){for(long v=m.Lower[j];v<=m.Upper[j];v++){x[j]=v;Visit(j+1);}return;}
                    vectors++;foreach(var r in m.Rows){Int128 v=0;for(int k=0;k<r.Index.Length;k++)v+=(Int128)r.Coeff[k]*x[r.Index[k]];if(v<r.L||v>r.U)return;}ok=true;
                }
                Visit(0);possible=ok;if(ok)feasible++;else inf++;
                if(next!=null){
                    if(ok)throw new Exception("false conflict");
                    void Reject(DivisibilityConflict p){bool bad=false;try{MatrixDivisibility.Verify(m,p);}catch{bad=true;}if(!bad)throw new Exception("tamper");rejected++;}
                    Reject(next with{Digest="wrong"});Reject(next with{Modulus=1});Reject(next with{Weights=new long[next.Weights.Length]});Reject(next with{Rows=next.Rows.Append(0).ToArray()});
                }else if(!ok)missed++;
                if(h%8 is 0 or 1 or 2 or 5&&next==null)throw new Exception("expected conflict");
            }
            Console.WriteLine(JsonSerializer.Serialize(new{kind="case",h,n,family=h%8,m,old,next,possible,oldMs,newMs,oldBytes,newBytes},CertifiedQuotient.Json));
        }
        Console.WriteLine(JsonSerializer.Serialize(new{kind="summary",cases,feasible,inf,oldCount,newCount,missed,rejected,vectors,valid=true}));
    }
    internal static void Replay(string a,string b){
        int cases=0,proofs=0;foreach(string f in new[]{a,b})foreach(string line in File.ReadLines(f)){
            using var d=JsonDocument.Parse(line);var e=d.RootElement;if(e.GetProperty("kind").GetString()=="summary")continue;cases++;
            var m=e.GetProperty("m").Deserialize<IntegralMatrix>(CertifiedQuotient.Json)!;
            if(e.GetProperty("old").ValueKind!=JsonValueKind.Null){MatrixModular.Verify(m,e.GetProperty("old").Deserialize<ModularConflict>(CertifiedQuotient.Json)!);proofs++;}
            if(e.GetProperty("next").ValueKind!=JsonValueKind.Null){MatrixDivisibility.Verify(m,e.GetProperty("next").Deserialize<DivisibilityConflict>(CertifiedQuotient.Json)!);proofs++;}
        }
        if(cases!=1216)throw new Exception("coverage");
        Console.WriteLine(JsonSerializer.Serialize(new{cases,proofs,valid=true}));
    }
}
