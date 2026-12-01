using System.Diagnostics;
using System.Text.Json;
internal static class MatrixAffineStudy
{
    internal static IntegralMatrix Model(int seed,int n,int family){
        var rnd=new Random(seed);var rows=new List<long[]>();var side=new List<WeightedRow>();var target=Enumerable.Range(0,n).Select(_=>(long)rnd.Next(0,2)).ToArray();
        void Add(int[] ix,long[] coeff,long rhs){var a=new long[n+1];for(int k=0;k<ix.Length;k++)a[ix[k]]=coeff[k];a[n]=rhs;rows.Add(a);}
        if(family==0||family==3||family==4){for(int i=0;i<n;i++)Add([i],[family==4?2:1],(family==4?2:1)*target[i]);if(family==3)Add([0],[1],1-target[0]);if(family==4)rows[0][n]=1;}
        else if(family==1||family==2||family==5){for(int i=0;i<n;i+=2)Add([i,i+1],[1,1],1);if(family==2){for(int i=0;i<n-2;i+=2)side.Add(new([i,i+2],[1,-1],-1,0));}if(family==5){for(int i=0;i<n;i+=2)side.Add(new([i],[1],0,1));}}
        else if(family==6){for(int i=0;i<n;i+=2)Add([i,i+1],[2,-3],target[i]*2-target[i+1]*3);}
        else{ // no equality, unsupported by candidate
            side.Add(new(Enumerable.Range(0,n).ToArray(),Enumerable.Repeat(1L,n).ToArray(),0,n/2));
        }
        // Invertible elementary row mixing hides original sparse components.
        if(rows.Count>1)for(int step=0;step<rows.Count*3;step++){
            int a=rnd.Next(rows.Count),b=rnd.Next(rows.Count-1);if(b>=a)b++;
            long sign=rnd.Next(0,2)==0?-1:1;var candidate=rows[a].Select((v,k)=>v+sign*rows[b][k]).ToArray();
            if(candidate.All(v=>Math.Abs(v)<=4096))rows[a]=candidate;
        }
        var eq=rows.Select(a=>{var ix=Enumerable.Range(0,n).Where(k=>a[k]!=0).ToArray();return new WeightedRow(ix,ix.Select(k=>a[k]).ToArray(),a[n],a[n]);});
        return new(n,new long[n],Enumerable.Repeat(1L,n).ToArray(),Enumerable.Range(0,n).Select(_=>(long)rnd.Next(-20,21)).ToArray(),rnd.Next(-10,11),seed%2==0?"min":"max",eq.Concat(side).ToArray());
    }
    internal static void Audit(){
        int cases=0,formal=0,inf=0,abstain=0,rejected=0;long masks=0;
        for(int h=0;h<128;h++){
            int family=h%8;var m=Model(4080101+h,8,family);long? optimum=null;
            for(int mask=0;mask<1<<m.N;mask++){
                masks++;var x=Enumerable.Range(0,m.N).Select(i=>(long)((mask>>i)&1)).ToArray();
                bool ok=true;foreach(var row in m.Rows){long v=0;for(int k=0;k<row.Index.Length;k++)v+=row.Coeff[k]*x[row.Index[k]];if(v<row.L||v>row.U){ok=false;break;}}
                if(!ok)continue;long z=MatrixAdmission.Value(m,x);if(optimum==null||(m.Sense=="min"?z<optimum:z>optimum))optimum=z;
            }
            var p=MatrixAffine.Produce(m);
            if(family==7){if(p!=null)throw new Exception("unsupported");abstain++;}
            else{
                if(p==null)throw new Exception("unexpected abstain");MatrixAffine.Verify(m,p);
                if(p.Value!=optimum||p.Status!=(optimum.HasValue?"Optimal":"Infeasible"))throw new Exception("oracle");
                if(p.Status=="Optimal")formal++;else inf++;
                void Reject(AffineProof bad){bool ok=false;try{MatrixAffine.Verify(m,bad);}catch{ok=true;}if(!ok)throw new Exception("tamper");rejected++;}
                Reject(p with{Digest="wrong"});Reject(p with{Rank=p.Rank+1});Reject(p with{Pivots=p.Pivots.Append(-1).ToArray()});Reject(p with{Status=p.Status=="Optimal"?"Infeasible":"Optimal"});
                if(p.Ops.Length>0){var ops=p.Ops.ToArray();ops[0]=ops[0] with{A=0};Reject(p with{Ops=ops});}
            }
            cases++;Console.WriteLine(JsonSerializer.Serialize(new{kind="case",h,family,m,p,optimum},CertifiedQuotient.Json));
        }
        Console.WriteLine(JsonSerializer.Serialize(new{kind="summary",cases,masks,formal,inf,abstain,rejected,valid=true}));
    }
    internal static void Study(){
        for(int h=0;h<64;h++){
            int family=h%8,n=h<32?24:48;var m=Model(4110101+h,n,family);
            for(int a=0;a<3;a++){
                int arm=(a+h)%3;long start=Stopwatch.GetTimestamp();string status,assurance,route;long? value;long[]? x;AffineProof? proof=null;int bytes,rank=0,groups=0,work=0;
                if(arm==2){
                    proof=MatrixAffine.Produce(m);
                    if(proof!=null){MatrixAffine.Verify(m,proof);status=proof.Status;assurance=status=="Optimal"?"ProvenOptimal":"ProvenInfeasible";value=proof.Value;x=proof.X;rank=proof.Rank;groups=proof.Groups;work=proof.Work;route="affine";}
                    else{var e=new MatrixDispatcher(laminar:true).Decide(m,new());MatrixVerifier.Replay(e);status=e.Status;assurance=e.Assurance;value=e.Value;x=e.X;route="fallback/"+e.Route;}
                    bytes=JsonSerializer.SerializeToUtf8Bytes(new{proof,status,assurance,value,x,route},CertifiedQuotient.Json).Length;
                }else if(arm==0){var e=new MatrixDispatcher(laminar:true).Decide(m,new());MatrixVerifier.Replay(e);status=e.Status;assurance=e.Assurance;value=e.Value;x=e.X;route=e.Route;bytes=JsonSerializer.SerializeToUtf8Bytes(e,CertifiedQuotient.Json).Length;}
                else{var e=MatrixReference.Highs(m);status=e.Status;assurance=MatrixVerifier.Assurance(status,false);x=e.Flow;value=x==null?null:MatrixAdmission.Value(m,x);route="highs";bytes=JsonSerializer.SerializeToUtf8Bytes(e,CertifiedQuotient.Json).Length;}
                double ms=(Stopwatch.GetTimestamp()-start)*1000d/Stopwatch.Frequency;
                Console.WriteLine(JsonSerializer.Serialize(new{kind="case",h,n,family,arm=new[]{"unified","highs","affine"}[arm],status,assurance,route,value,x,rank,groups,work,ms,bytes,m,proof},CertifiedQuotient.Json));
            }
        }
    }
    internal static void Replay(string audit,string study){
        int count=0,formal=0,inf=0;
        foreach(string path in new[]{audit,study})foreach(string line in File.ReadLines(path)){
            using var d=JsonDocument.Parse(line);var e=d.RootElement;if(e.GetProperty("kind").GetString()!="case"||!e.TryGetProperty("p",out var v)&&!e.TryGetProperty("proof",out v)||v.ValueKind==JsonValueKind.Null)continue;
            var m=e.GetProperty("m").Deserialize<IntegralMatrix>(CertifiedQuotient.Json)!;var p=v.Deserialize<AffineProof>(CertifiedQuotient.Json)!;
            MatrixAffine.Verify(m,p);count++;if(p.Status=="Optimal")formal++;else inf++;
        }
        Console.WriteLine(JsonSerializer.Serialize(new{count,formal,inf,valid=true}));
    }
}
