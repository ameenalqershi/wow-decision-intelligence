using System.Diagnostics;
using System.Text.Json;
internal static class MatrixAffineSideStudy
{
    private static IntegralMatrix Model(int seed,int n,int family){
        var m=MatrixAffineStudy.Model(seed,n,1);var rng=new Random(seed+7);var rows=m.Rows.ToList();
        if(family==3)return m; // no side controls
        for(int h=0;h<Math.Max(2,n/4);h++){
            var a=new long[n];long shift=0;
            for(int i=0;i<n;i+=2){long k=rng.Next(-3,4);a[i]=a[i+1]=k;shift+=k;}
            if(family==1)a[2*(h%(n/2))]+=1; // local inequality after substitution
            if(family==2){a[2*(h%(n/2))]++;a[2*((h+1)%(n/2))]--;} // true coupling
            long l=shift+(family==0?-1:family==1?0:-1),u=shift+(family==0?1:family==1?1:0);
            // Some contradictions hidden inside equality span.
            if(family==0&&seed%5==0&&h==0){l=shift+1;u=shift+2;}
            var ix=Enumerable.Range(0,n).Where(k=>a[k]!=0).ToArray();rows.Add(new(ix,ix.Select(k=>a[k]).ToArray(),l,u));
        }
        return m with{Rows=rows.ToArray()};
    }
    internal static void Audit(){
        int count=0,formal=0,inf=0,rejected=0;long masks=0;
        for(int h=0;h<96;h++){
            var m=Model(4200101+h,8,h%4);long? optimum=null;
            for(int mask=0;mask<1<<m.N;mask++){
                masks++;var x=Enumerable.Range(0,m.N).Select(k=>(long)((mask>>k)&1)).ToArray();
                if(m.Rows.Any(r=>{long s=r.Index.Select((k,j)=>x[k]*r.Coeff[j]).Sum();return s<r.L||s>r.U;}))continue;
                long v=MatrixAdmission.Value(m,x);if(optimum==null||(m.Sense=="min"?v<optimum:v>optimum))optimum=v;
            }
            var p=MatrixAffineSide.Produce(m)??throw new Exception("audit abstain");MatrixAffineSide.Verify(m,p);
            if(p.Inner.Value!=optimum||p.Inner.Status!=(optimum.HasValue?"Optimal":"Infeasible"))throw new Exception("oracle");
            if(optimum.HasValue)formal++;else inf++;
            void Reject(AffineSideProof bad){bool ok=false;try{MatrixAffineSide.Verify(m,bad);}catch{ok=true;}if(!ok)throw new Exception("tamper");rejected++;}
            Reject(p with{Digest="wrong"});Reject(p with{Pivots=p.Pivots.Append(-1).ToArray()});var q=MatrixAdmission.Snapshot(p.Reduced);q.Cost[0]++;Reject(p with{Reduced=q});
            if(p.Sides.Length>0){var ops=p.Sides.ToArray();ops[0]=ops[0] with{A=-1};Reject(p with{Sides=ops});}
            count++;Console.WriteLine(JsonSerializer.Serialize(new{kind="case",h,m,p,optimum},CertifiedQuotient.Json));
        }
        Console.WriteLine(JsonSerializer.Serialize(new{kind="summary",count,masks,formal,inf,rejected,valid=true}));
    }
    internal static void Study(){
        for(int h=0;h<64;h++){
            int n=h<32?24:48,family=h%4;var m=Model(4230101+h,n,family);
            for(int a=0;a<3;a++){
                int arm=(a+h)%3;long start=Stopwatch.GetTimestamp();AffineProof? p=null;AffineSideProof? s=null;MatrixEvidence? f=null;string status,assurance;long? value;int groups=0,work=0;
                if(arm==1)p=MatrixAffine.Produce(m,256);
                if(arm==2)s=MatrixAffineSide.Produce(m,256);
                if(p!=null){MatrixAffine.Verify(m,p);status=p.Status;value=p.Value;assurance=status=="Optimal"?"ProvenOptimal":"ProvenInfeasible";groups=p.Groups;work=p.Work;}
                else if(s!=null){MatrixAffineSide.Verify(m,s);status=s.Inner.Status;value=s.Inner.Value;assurance=status=="Optimal"?"ProvenOptimal":"ProvenInfeasible";groups=s.Inner.Groups;work=s.Inner.Work;}
                else{f=new MatrixDispatcher(laminar:true).Decide(m,new());MatrixVerifier.Replay(f);status=f.Status;value=f.Value;assurance=f.Assurance;}
                int bytes=JsonSerializer.SerializeToUtf8Bytes(new{m,p,s,f},CertifiedQuotient.Json).Length;
                double ms=(Stopwatch.GetTimestamp()-start)*1000d/Stopwatch.Frequency;
                Console.WriteLine(JsonSerializer.Serialize(new{kind="case",h,n,family,arm=new[]{"unified","affine","side"}[arm],status,value,assurance,accepted=p!=null||s!=null,groups,work,ms,bytes,m,p,s,f},CertifiedQuotient.Json));
            }
        }
    }
    internal static void Replay(string a,string b){
        int count=0,side=0,affine=0,fallback=0;
        foreach(string file in new[]{a,b})foreach(string l in File.ReadLines(file)){
            using var d=JsonDocument.Parse(l);var e=d.RootElement;if(e.GetProperty("kind").GetString()!="case")continue;
            var m=e.GetProperty("m").Deserialize<IntegralMatrix>(CertifiedQuotient.Json)!;
            if(file==a){MatrixAffineSide.Verify(m,e.GetProperty("p").Deserialize<AffineSideProof>(CertifiedQuotient.Json)!);side++;}
            else if(e.GetProperty("s").ValueKind!=JsonValueKind.Null){MatrixAffineSide.Verify(m,e.GetProperty("s").Deserialize<AffineSideProof>(CertifiedQuotient.Json)!);side++;}
            else if(e.GetProperty("p").ValueKind!=JsonValueKind.Null){MatrixAffine.Verify(m,e.GetProperty("p").Deserialize<AffineProof>(CertifiedQuotient.Json)!);affine++;}
            else{var f=e.GetProperty("f").Deserialize<MatrixEvidence>(CertifiedQuotient.Json)!;if(f.Digest!=MatrixAdmission.Digest(m))throw new Exception("source");MatrixVerifier.Replay(f);fallback++;}
            count++;
        }
        if(count!=288)throw new Exception("coverage");
        Console.WriteLine(JsonSerializer.Serialize(new{count,side,affine,fallback,valid=true}));
    }
}
