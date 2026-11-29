using System.Diagnostics;
using System.Text.Json;
internal static class MatrixPairConflictStudy
{
    internal static void Run(bool audit){
        int cases=audit?1024:192,feasible=0,inf=0,extended=0,pair=0,combined=0,reject=0;long vectors=0;
        for(int h=0;h<cases;h++){
            int n=audit?6+h%3:h<96?24:48;
            var m=MatrixDivisibilityStudy.Model(h,(audit?4560101:4590101)+h,n);
            if(!audit&&h%8>=6)m=MatrixAffineScaleStudy.Structured(4590101+h,n,h%8);
            DivisibilityConflict?[] proofs=new DivisibilityConflict?[3];double[] ms=new double[3];int[] bytes=new int[3];
            for(int k=0;k<3;k++){
                int arm=(h+k)%3;long start=Stopwatch.GetTimestamp();
                var p=arm==0?MatrixDivisibility.Produce(m):MatrixPairConflict.Produce(m);
                if(arm==2&&p==null)p=MatrixDivisibility.Produce(m);
                if(p!=null)MatrixDivisibility.Verify(m,p);
                proofs[arm]=p;bytes[arm]=JsonSerializer.SerializeToUtf8Bytes(new{m,p},CertifiedQuotient.Json).Length;
                ms[arm]=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            }
            if(proofs[2]==null&&(proofs[0]!=null||proofs[1]!=null))throw new Exception("lost conflict");
            if(proofs[0]!=null)extended++;if(proofs[1]!=null)pair++;if(proofs[2]!=null)combined++;
            bool? possible=null;
            if(audit){
                bool ok=false;var x=new long[n];
                void Visit(int j){
                    if(j<n){for(long v=m.Lower[j];v<=m.Upper[j];v++){x[j]=v;Visit(j+1);}return;}
                    vectors++;foreach(var r in m.Rows){Int128 v=0;for(int k=0;k<r.Index.Length;k++)v+=(Int128)r.Coeff[k]*x[r.Index[k]];if(v<r.L||v>r.U)return;}ok=true;
                }
                Visit(0);possible=ok;if(ok)feasible++;else inf++;
                if(ok&&proofs.Any(p=>p!=null))throw new Exception("false conflict");
                if(h%8 is 0 or 1 or 2 or 4 or 5&&proofs[1]==null)throw new Exception("planted pair");
                if(proofs[1]!=null){
                    var p=proofs[1]!;
                    void Reject(DivisibilityConflict q){bool bad=false;try{MatrixDivisibility.Verify(m,q);}catch{bad=true;}if(!bad)throw new Exception("tamper");reject++;}
                    Reject(p with{Digest="wrong"});Reject(p with{Modulus=1});Reject(p with{Weights=new long[p.Weights.Length]});Reject(p with{Rows=p.Rows.Append(0).ToArray()});
                }
            }
            Console.WriteLine(JsonSerializer.Serialize(new{kind="case",h,n,family=h%8,m,proofs,possible,ms,bytes},CertifiedQuotient.Json));
        }
        Console.WriteLine(JsonSerializer.Serialize(new{kind="summary",cases,feasible,inf,extended,pair,combined,reject,vectors,valid=true}));
    }
    internal static void Replay(string a,string b){
        int cases=0,proofs=0;
        foreach(string f in new[]{a,b})foreach(string l in File.ReadLines(f)){
            using var doc=JsonDocument.Parse(l);var e=doc.RootElement;if(e.GetProperty("kind").GetString()=="summary")continue;
            var m=e.GetProperty("m").Deserialize<IntegralMatrix>(CertifiedQuotient.Json)!;
            foreach(var p in e.GetProperty("proofs").EnumerateArray())if(p.ValueKind!=JsonValueKind.Null){MatrixDivisibility.Verify(m,p.Deserialize<DivisibilityConflict>(CertifiedQuotient.Json)!);proofs++;}
            cases++;
        }
        if(cases!=1216)throw new Exception("coverage");
        Console.WriteLine(JsonSerializer.Serialize(new{cases,proofs,valid=true}));
    }
}
