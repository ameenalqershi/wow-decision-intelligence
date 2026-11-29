using System.Diagnostics;
using System.Text.Json;
internal static class MatrixAffineGateStudy
{
    private static IntegralMatrix Model(int seed,int family){
        var rnd=new Random(seed);int n=4;var lo=Enumerable.Range(0,n).Select(_=>(long)rnd.Next(-2,0)).ToArray();var hi=Enumerable.Range(0,n).Select(_=>(long)rnd.Next(1,3)).ToArray();
        var target=Enumerable.Range(0,n).Select(i=>(long)rnd.Next((int)lo[i],(int)hi[i]+1)).ToArray();
        var rows=new List<WeightedRow>();
        void Add(int[] ix,long[] a,long rhs)=>rows.Add(new(ix,a,rhs,rhs));
        if(family==0){for(int k=0;k<n;k++)Add([k],[2+k],(2+k)*target[k]);}
        else if(family==1){Add([0,1],[2,-3],2*target[0]-3*target[1]);Add([2,3],[3,2],3*target[2]+2*target[3]);}
        else if(family==2){Add([0,1],[2,-3],2*target[0]-3*target[1]);Add([2,3],[3,2],3*target[2]+2*target[3]);rows.Add(new([1,3],[1,-1],-1,1));}
        else if(family==3){Add([0],[2],1);Add([1,2],[1,-1],0);}
        else if(family==4){Add([0,1],[1,1],0);Add([0,1],[2,2],1);}
        else if(family==5){Add([0,1],[1,-1],target[0]-target[1]);rows.Add(new([],[],1,2));}
        else if(family==6){Add([0,1,2,3],[1,-1,2,-2],target[0]-target[1]+2*target[2]-2*target[3]);}
        else {Add([0,1],[1,-1],0);lo[0]=hi[0]=0;lo[1]=hi[1]=1;}
        return new(n,lo,hi,Enumerable.Range(0,n).Select(_=>(long)rnd.Next(-10,11)).ToArray(),rnd.Next(-10,11),seed%2==0?"min":"max",rows.ToArray());
    }
    internal static void Audit(){
        int cases=0,optimal=0,infeasible=0,rejected=0;long assignments=0;
        for(int h=0;h<64;h++){
            var m=Model(4140101+h,h%8);long? optimum=null;var x=new long[m.N];
            void Visit(int i){
                if(i<m.N){for(long k=m.Lower[i];k<=m.Upper[i];k++){x[i]=k;Visit(i+1);}return;}
                assignments++;
                foreach(var r in m.Rows){long z=0;for(int j=0;j<r.Index.Length;j++)z+=r.Coeff[j]*x[r.Index[j]];if(z<r.L||z>r.U)return;}
                long v=MatrixAdmission.Value(m,x);if(optimum==null||(m.Sense=="min"?v<optimum:v>optimum))optimum=v;
            }
            Visit(0);var p=MatrixAffine.Produce(m)??throw new Exception("signed abstain");MatrixAffine.Verify(m,p);
            if(p.Value!=optimum||p.Status!=(optimum.HasValue?"Optimal":"Infeasible"))throw new Exception("signed oracle");
            if(optimum.HasValue)optimal++;else infeasible++;
            void Reject(AffineProof bad){bool ok=false;try{MatrixAffine.Verify(m,bad);}catch{ok=true;}if(!ok)throw new Exception("tamper");rejected++;}
            Reject(p with{Digest="wrong"});Reject(p with{Status=p.Status=="Optimal"?"Infeasible":"Optimal"});Reject(p with{Pivots=p.Pivots.Select(_=>-1).ToArray()});
            if(p.X!=null){var bad=p.X.ToArray();bad[0]=m.Upper[0]+1;Reject(p with{X=bad});}
            cases++;Console.WriteLine(JsonSerializer.Serialize(new{kind="case",h,m,p,optimum},CertifiedQuotient.Json));
        }
        // Explicit connected free-domain explosion; gate must abstain without claiming infeasibility.
        int n=24;var wide=new IntegralMatrix(n,new long[n],Enumerable.Repeat(1L,n).ToArray(),new long[n],0,"min",[new(Enumerable.Range(0,n).ToArray(),Enumerable.Repeat(1L,n).ToArray(),12,12)]);
        if(MatrixAffine.Produce(wide,256)!=null||MatrixAffine.Produce(wide)!=null)throw new Exception("work limit");
        var unsupported=wide with{Rows=[new(Enumerable.Range(0,n).ToArray(),Enumerable.Repeat(1L,n).ToArray(),0,12)]};
        if(MatrixAffine.Produce(unsupported)!=null)throw new Exception("no equality");
        Console.WriteLine(JsonSerializer.Serialize(new{kind="summary",cases,assignments,optimal,infeasible,rejected,workAbstain=1,noEqualityAbstain=1,valid=true}));
    }
    internal static void Study(){
        for(int h=0;h<64;h++){
            int family=h%8,n=h<32?24:48;var m=MatrixAffineStudy.Model(4170101+h,n,family);
            for(int a=0;a<3;a++){
                int arm=(a+h)%3;long start=Stopwatch.GetTimestamp();string status,assurance,route;long? value;AffineProof? proof=null;MatrixEvidence? fallback=null;
                if(arm>0)proof=MatrixAffine.Produce(m,arm==1?MatrixAffine.MaxWork:256);
                if(proof!=null){MatrixAffine.Verify(m,proof);status=proof.Status;assurance=status=="Optimal"?"ProvenOptimal":"ProvenInfeasible";value=proof.Value;route="affine";}
                else{fallback=new MatrixDispatcher(laminar:true).Decide(m,new());MatrixVerifier.Replay(fallback);status=fallback.Status;assurance=fallback.Assurance;value=fallback.Value;route=(arm==0?"":"fallback/")+fallback.Route;}
                int bytes=JsonSerializer.SerializeToUtf8Bytes(new{source=m,proof,fallback},CertifiedQuotient.Json).Length;
                double ms=(Stopwatch.GetTimestamp()-start)*1000d/Stopwatch.Frequency;
                Console.WriteLine(JsonSerializer.Serialize(new{kind="case",h,family,n,arm=new[]{"unified","unrestricted","gated"}[arm],status,assurance,value,route,ms,bytes,m,proof,fallback},CertifiedQuotient.Json));
            }
        }
    }
    internal static void Replay(string audit,string study){
        int proofs=0,fallbacks=0;
        foreach(string file in new[]{audit,study})foreach(string line in File.ReadLines(file)){
            using var d=JsonDocument.Parse(line);var e=d.RootElement;if(e.GetProperty("kind").GetString()!="case")continue;
            var m=e.GetProperty("m").Deserialize<IntegralMatrix>(CertifiedQuotient.Json)!;
            if(e.TryGetProperty("p",out var p)||e.TryGetProperty("proof",out p)){
                if(p.ValueKind!=JsonValueKind.Null){MatrixAffine.Verify(m,p.Deserialize<AffineProof>(CertifiedQuotient.Json)!);proofs++;continue;}
            }
            var f=e.GetProperty("fallback").Deserialize<MatrixEvidence>(CertifiedQuotient.Json)!;
            if(MatrixAdmission.Digest(m)!=f.Digest)throw new Exception("source");MatrixVerifier.Replay(f);fallbacks++;
        }
        Console.WriteLine(JsonSerializer.Serialize(new{proofs,fallbacks,records=proofs+fallbacks,valid=true}));
    }
}
