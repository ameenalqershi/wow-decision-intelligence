using System.Diagnostics;
using System.Text.Json;
internal static class MatrixAffineCompactStudy
{
    internal static void Audit(){
        int count=0,accepted=0,abstain=0,optimal=0,inf=0,rejected=0;long vectors=0;
        for(int h=0;h<512;h++){
            var m=MatrixAffineScaleStudy.RandomModel(4320101+h,h%2==0?8:4+h%3,h%8);
            var old=MatrixAffineSide.Produce(m);AffineCompactProof? p=null;long? best=null;var x=new long[m.N];
            void Visit(int d){
                if(d<m.N){for(long v=m.Lower[d];v<=m.Upper[d];v++){x[d]=v;Visit(d+1);}return;}
                vectors++;
                foreach(var row in m.Rows){Int128 v=0;for(int k=0;k<row.Index.Length;k++)v+=(Int128)row.Coeff[k]*x[row.Index[k]];if(v<row.L||v>row.U)return;}
                long z=MatrixAdmission.Value(m,x);if(best==null||(m.Sense=="min"?z<best:z>best))best=z;
            }
            Visit(0);
            if(old==null)abstain++;
            else{
                MatrixAffineSide.Verify(m,old);p=MatrixAffineCompact.Pack(old);MatrixAffineCompact.Verify(m,p);accepted++;
                if(p.Inner.Value!=best||p.Inner.Status!=(best.HasValue?"Optimal":"Infeasible"))throw new Exception("oracle");
                if(best.HasValue)optimal++;else inf++;
                void Reject(AffineCompactProof bad){bool ok=false;try{MatrixAffineCompact.Verify(m,bad);}catch{ok=true;}if(!ok)throw new Exception("tamper");rejected++;}
                Reject(p with{Digest="wrong"});Reject(p with{Pivots=p.Pivots.Append(-1).ToArray()});
                Reject(p with{Inner=p.Inner with{Digest="wrong"}});Reject(p with{Inner=p.Inner with{Status=p.Inner.Status=="Optimal"?"Infeasible":"Optimal"}});
                if(p.Equalities.Length>0){var ops=p.Equalities.ToArray();ops[0]=ops[0] with{Divide=0};Reject(p with{Equalities=ops});}
                if(p.Sides.Length>0){var ops=p.Sides.ToArray();ops[0]=ops[0] with{A=-1};Reject(p with{Sides=ops});}
            }
            count++;Console.WriteLine(JsonSerializer.Serialize(new{kind="case",h,m,p,old,best},CertifiedQuotient.Json));
        }
        Console.WriteLine(JsonSerializer.Serialize(new{kind="summary",count,accepted,abstain,optimal,inf,rejected,vectors,valid=true}));
    }
    internal static void Study(){
        for(int h=0;h<192;h++){
            int n=new[]{24,48,96}[h/64];var m=MatrixAffineScaleStudy.Structured(4350101+h,n,h%8);
            var old=MatrixAffineSide.Produce(m);
            if(old==null){Console.WriteLine(JsonSerializer.Serialize(new{kind="abstain",h,n,m},CertifiedQuotient.Json));continue;}
            AffineCompactProof? p=null;
            for(int a=0;a<2;a++){
                int arm=(a+h)%2;long start=Stopwatch.GetTimestamp();int bytes;double verify,encode;
                if(arm==0){
                    MatrixAffineSide.Verify(m,old);verify=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                    start=Stopwatch.GetTimestamp();bytes=JsonSerializer.SerializeToUtf8Bytes(new{m,proof=old},CertifiedQuotient.Json).Length;encode=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                }else{
                    p=MatrixAffineCompact.Pack(old);MatrixAffineCompact.Verify(m,p);verify=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                    start=Stopwatch.GetTimestamp();bytes=JsonSerializer.SerializeToUtf8Bytes(new{m,proof=p},CertifiedQuotient.Json).Length;encode=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                }
                Console.WriteLine(JsonSerializer.Serialize(new{kind="case",h,n,arm=arm==0?"full":"compact",verify,encode,ms=verify+encode,bytes,m,proof=arm==0?(object)old:p!},CertifiedQuotient.Json));
            }
        }
    }
    internal static void Replay(string a,string b){
        int records=0,proofs=0,abstain=0;
        foreach(string f in new[]{a,b})foreach(string line in File.ReadLines(f)){
            using var d=JsonDocument.Parse(line);var e=d.RootElement;string kind=e.GetProperty("kind").GetString()!;
            if(kind=="summary")continue;records++;
            if(kind=="abstain"){abstain++;continue;}
            var m=e.GetProperty("m").Deserialize<IntegralMatrix>(CertifiedQuotient.Json)!;
            if(f==a){
                var p=e.GetProperty("p");if(p.ValueKind==JsonValueKind.Null){abstain++;continue;}
                MatrixAffineCompact.Verify(m,p.Deserialize<AffineCompactProof>(CertifiedQuotient.Json)!);
                MatrixAffineSide.Verify(m,e.GetProperty("old").Deserialize<AffineSideProof>(CertifiedQuotient.Json)!);proofs+=2;
            }else{
                if(e.GetProperty("arm").GetString()=="full")MatrixAffineSide.Verify(m,e.GetProperty("proof").Deserialize<AffineSideProof>(CertifiedQuotient.Json)!);
                else MatrixAffineCompact.Verify(m,e.GetProperty("proof").Deserialize<AffineCompactProof>(CertifiedQuotient.Json)!);
                proofs++;
            }
        }
        Console.WriteLine(JsonSerializer.Serialize(new{records,proofs,abstain,valid=true}));
    }
}
