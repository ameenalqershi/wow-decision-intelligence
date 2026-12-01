using System.Diagnostics;
using System.Text.Json;
internal static class MatrixModularStudy
{
    // Two equations imply p*x0=1; neither row alone has a gcd contradiction.
    // Fixed-variable variants conceal the contradiction until domain substitution.
    private static IntegralMatrix Model(int seed,int n,int family){
        if(family>=4)return MatrixAffineScaleStudy.RandomModel(seed,n,family);
        var rnd=new Random(seed);int p=MatrixModular.Primes[seed%6];
        var lo=new long[n];var hi=Enumerable.Repeat(1L,n).ToArray();var rows=new List<WeightedRow>();
        if(family==0||family==1){
            rows.Add(new([0,1],[1,1],1,1));
            rows.Add(new([0,1],[p+1,1],family==0?2:1,family==0?2:1));
        }else{
            lo[2]=hi[2]=1;
            rows.Add(new([0,1,2],[1,1,2],3,3));
            rows.Add(new([0,1,2],[p+1,1,3],family==2?5:4,family==2?5:4));
        }
        for(int i=3;i<n;i+=2)if(i+1<n)rows.Add(new([i,i+1],[1,1],1,1));
        // Add interval rows containing only free unrelated variables, when available.
        if(n>=6)rows.Add(new([n-2,n-1],[1,-1],-1,1));
        return new(n,lo,hi,Enumerable.Range(0,n).Select(_=>(long)rnd.Next(-10,11)).ToArray(),0,"max",rows.ToArray());
    }
    internal static void Audit(){
        int cases=0,conflicts=0,feasible=0,infeasible=0,missed=0,rejected=0;long vectors=0;
        for(int h=0;h<1536;h++){
            int family=h%8,n=6+h%3;var m=Model(4380101+h,n,family);var p=MatrixModular.Produce(m);
            bool possible=false;var x=new long[n];
            void Visit(int d){
                if(d<n){for(long v=m.Lower[d];v<=m.Upper[d];v++){x[d]=v;Visit(d+1);}return;}
                vectors++;foreach(var r in m.Rows){long v=r.Index.Select((k,j)=>r.Coeff[j]*x[k]).Sum();if(v<r.L||v>r.U)return;}possible=true;
            }
            Visit(0);if(possible)feasible++;else infeasible++;
            if(p!=null){
                MatrixModular.Verify(m,p);if(possible)throw new Exception("false conflict");conflicts++;
                void Reject(ModularConflict q){bool ok=false;try{MatrixModular.Verify(m,q);}catch{ok=true;}if(!ok)throw new Exception("tamper");rejected++;}
                Reject(p with{Digest="wrong"});Reject(p with{Modulus=1});Reject(p with{Weights=new int[p.Weights.Length]});Reject(p with{Weights=p.Weights.Append(0).ToArray()});
            }else if(!possible)missed++;
            if(family is 0 or 2&&p==null)throw new Exception("planted conflict missed");
            cases++;Console.WriteLine(JsonSerializer.Serialize(new{kind="case",h,family,m,p,possible},CertifiedQuotient.Json));
        }
        Console.WriteLine(JsonSerializer.Serialize(new{kind="summary",cases,conflicts,feasible,infeasible,missed,rejected,vectors,valid=true}));
    }
    internal static void Study(){
        for(int h=0;h<192;h++){
            int family=h%8,n=h<96?24:48;
            var m=family<4?Model(4410101+h,n,family):MatrixAffineScaleStudy.Structured(4410101+h,n,family);
            for(int a=0;a<2;a++){
                int arm=(a+h)%2;long start=Stopwatch.GetTimestamp();ModularConflict? p=null;AffineSideProof? proof=null;MatrixEvidence? fallback=null;
                if(arm==1)p=MatrixModular.Produce(m);
                string status,assurance;long? value;
                if(p!=null){MatrixModular.Verify(m,p);status="Infeasible";assurance="ProvenInfeasible";value=null;}
                else if((proof=MatrixAffineSide.Produce(m))!=null){MatrixAffineSide.Verify(m,proof);status=proof.Inner.Status;assurance=MatrixVerifier.Assurance(status,true);value=proof.Inner.Value;}
                else{fallback=new MatrixDispatcher(laminar:true).Decide(m,new());MatrixVerifier.Replay(fallback);status=fallback.Status;assurance=fallback.Assurance;value=fallback.Value;}
                int bytes=JsonSerializer.SerializeToUtf8Bytes(new{m,p,proof,fallback},CertifiedQuotient.Json).Length;
                double ms=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                Console.WriteLine(JsonSerializer.Serialize(new{kind="case",h,n,family,arm=arm==0?"prior":"modular",status,assurance,value,ms,bytes,m,p,proof,fallback},CertifiedQuotient.Json));
            }
        }
    }
    internal static void Replay(string a,string b){
        int records=0,modular=0,affine=0,fallbacks=0,abstain=0;
        foreach(string f in new[]{a,b})foreach(string line in File.ReadLines(f)){
            using var d=JsonDocument.Parse(line);var e=d.RootElement;if(e.GetProperty("kind").GetString()=="summary")continue;
            var m=e.GetProperty("m").Deserialize<IntegralMatrix>(CertifiedQuotient.Json)!;var p=e.GetProperty("p");
            if(p.ValueKind!=JsonValueKind.Null){MatrixModular.Verify(m,p.Deserialize<ModularConflict>(CertifiedQuotient.Json)!);modular++;}
            else if(f==a)abstain++;
            else if(e.GetProperty("proof").ValueKind!=JsonValueKind.Null){MatrixAffineSide.Verify(m,e.GetProperty("proof").Deserialize<AffineSideProof>(CertifiedQuotient.Json)!);affine++;}
            else{var q=e.GetProperty("fallback").Deserialize<MatrixEvidence>(CertifiedQuotient.Json)!;if(q.Digest!=MatrixAdmission.Digest(m))throw new Exception("source");MatrixVerifier.Replay(q);fallbacks++;}
            records++;
        }
        if(records!=1920)throw new Exception("coverage");
        Console.WriteLine(JsonSerializer.Serialize(new{records,modular,affine,fallbacks,abstain,valid=true}));
    }
}
