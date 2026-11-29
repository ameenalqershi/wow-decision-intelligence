using System.Diagnostics;
using System.Text.Json;
internal static class MatrixAffinePackedStudy
{
    internal static void Audit(){
        int cases=0,accepted=0,abstained=0,rejected=0;long vectors=0;
        for(int h=0;h<512;h++){
            var m=MatrixAffineScaleStudy.RandomModel(4440101+h,h%2==0?8:4+h%3,h%8);
            var full=MatrixAffineSide.Produce(m);AffinePackedProof? p=null;long? best=null;var x=new long[m.N];
            void Visit(int d){
                if(d<m.N){for(long v=m.Lower[d];v<=m.Upper[d];v++){x[d]=v;Visit(d+1);}return;}
                vectors++;
                foreach(var r in m.Rows){Int128 v=0;for(int i=0;i<r.Index.Length;i++)v+=(Int128)r.Coeff[i]*x[r.Index[i]];if(v<r.L||v>r.U)return;}
                long z=MatrixAdmission.Value(m,x);if(best==null||(m.Sense=="min"?z<best:z>best))best=z;
            }
            Visit(0);
            if(full==null)abstained++;
            else{
                MatrixAffineSide.Verify(m,full);p=MatrixAffinePacked.Pack(full);MatrixAffinePacked.Verify(m,p);accepted++;
                if(p.Inner.Value!=best||p.Inner.Status!=(best.HasValue?"Optimal":"Infeasible"))throw new Exception("oracle");
                var decoded=MatrixAffinePacked.Decode(p);
                if(!decoded.Equalities.SequenceEqual(full.Equalities)||!decoded.Sides.SequenceEqual(full.Sides)||!decoded.Inner.Ops.SequenceEqual(full.Inner.Ops))throw new Exception("codec");
                void Reject(AffinePackedProof bad){bool ok=false;try{MatrixAffinePacked.Verify(m,bad);}catch{ok=true;}if(!ok)throw new Exception("tamper");rejected++;}
                Reject(p with{Digest="wrong"});Reject(p with{Transcript=p.Transcript.SkipLast(1).ToArray()});
                Reject(p with{Transcript=p.Transcript.Append((byte)0).ToArray()});Reject(p with{Transcript=[2,0,0,0]});
                Reject(p with{Transcript=[1,128,0,0,0]});Reject(p with{Transcript=[1,255,255,127,0,0]});
                Reject(p with{Transcript=[1,128,128,128,128,128,128,128,128,0,0]});
                Reject(p with{Inner=p.Inner with{Ops=[new(0,1,1,1,1)]}});
            }
            cases++;Console.WriteLine(JsonSerializer.Serialize(new{kind="case",h,m,p,best},CertifiedQuotient.Json));
        }
        // Separate exact boundary codec checks for all signed values and indices, independent of mathematical admissibility.
        long lim=1L<<50;var ops=new[]{new AffineOp(0,127,-lim,lim,1),new AffineOp(127,0,0,-1,lim)};
        var dummy=new AffineProof("x",ops,[],"Infeasible",null,null,0,0,0);
        var q=new AffineSideProof("x",ops,[],[new(0,127,lim,-lim,lim)],new IntegralMatrix(1,[0],[1],[0],0,"min",[]),dummy);
        var pp=MatrixAffinePacked.Pack(q);var dd=MatrixAffinePacked.Decode(pp);
        if(!dd.Equalities.SequenceEqual(ops)||!dd.Inner.Ops.SequenceEqual(ops)||!dd.Sides.SequenceEqual(q.Sides))throw new Exception("boundary");
        bool huge=false;try{MatrixAffinePacked.Decode(pp with{Transcript=new byte[2*1024*1024+1]});}catch{huge=true;}if(!huge)throw new Exception("size");
        Console.WriteLine(JsonSerializer.Serialize(new{kind="summary",cases,accepted,abstained,rejected,vectors,boundary=1,sizeRejected=1,valid=true}));
    }
    internal static void Study(){
        for(int h=0;h<192;h++){
            int n=new[]{24,48,96}[h/64];var m=MatrixAffineScaleStudy.Structured(4470101+h,n,h%8);
            var f=MatrixAffineSide.Produce(m);
            if(f==null){Console.WriteLine(JsonSerializer.Serialize(new{kind="abstain",h,n,m},CertifiedQuotient.Json));continue;}
            for(int a=0;a<3;a++){
                int arm=(a+h)%3;long start=Stopwatch.GetTimestamp();object proof;
                if(arm==0){MatrixAffineSide.Verify(m,f);proof=f;}
                else if(arm==1){var q=MatrixAffineCompact.Pack(f);MatrixAffineCompact.Verify(m,q);proof=q;}
                else{var q=MatrixAffinePacked.Pack(f);MatrixAffinePacked.Verify(m,q);proof=q;}
                double verify=Stopwatch.GetElapsedTime(start).TotalMilliseconds;start=Stopwatch.GetTimestamp();
                int bytes=JsonSerializer.SerializeToUtf8Bytes(new{m,proof},CertifiedQuotient.Json).Length;
                double encode=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                Console.WriteLine(JsonSerializer.Serialize(new{kind="case",h,n,arm=new[]{"full","compact","packed"}[arm],verify,encode,ms=verify+encode,bytes,m,proof},CertifiedQuotient.Json));
            }
        }
    }
    internal static void Replay(string a,string b){
        int records=0,proofs=0,abstentions=0;
        foreach(string f in new[]{a,b})foreach(string line in File.ReadLines(f)){
            using var d=JsonDocument.Parse(line);var e=d.RootElement;string k=e.GetProperty("kind").GetString()!;
            if(k=="summary")continue;records++;
            if(k=="abstain"){abstentions++;continue;}
            var m=e.GetProperty("m").Deserialize<IntegralMatrix>(CertifiedQuotient.Json)!;
            if(f==a){var p=e.GetProperty("p");if(p.ValueKind==JsonValueKind.Null){abstentions++;continue;}MatrixAffinePacked.Verify(m,p.Deserialize<AffinePackedProof>(CertifiedQuotient.Json)!);}
            else{var p=e.GetProperty("proof");switch(e.GetProperty("arm").GetString()){
                case "full":MatrixAffineSide.Verify(m,p.Deserialize<AffineSideProof>(CertifiedQuotient.Json)!);break;
                case "compact":MatrixAffineCompact.Verify(m,p.Deserialize<AffineCompactProof>(CertifiedQuotient.Json)!);break;
                case "packed":MatrixAffinePacked.Verify(m,p.Deserialize<AffinePackedProof>(CertifiedQuotient.Json)!);break;
                default:throw new Exception("arm");}}
            proofs++;
        }
        Console.WriteLine(JsonSerializer.Serialize(new{records,proofs,abstentions,valid=true}));
    }
    internal static void ModularBoundaries(){
        int checks=0;
        foreach(int p in new[]{2,3,5,7,11,13}){
            var m=new IntegralMatrix(2,[0,0],[1,1],[0,0],0,"min",[new([0,1],[1,1],1,1),new([0,1],[p+1,1],2,2)]);
            var c=MatrixModular.Produce(m)??throw new Exception("prime missed");MatrixModular.Verify(m,c);if(c.Modulus!=p)throw new Exception("prime");checks++;
        }
        // Rationally feasible but integer-infeasible; supported primes cannot detect 17*x=1.
        var missed=new IntegralMatrix(1,[0],[1],[0],0,"min",[new([0],[17],1,1)]);
        if(MatrixModular.Produce(missed)!=null)throw new Exception("unsupported prime");
        // Prime-power contradiction invisible modulo p itself: 4*x=2.
        var power=new IntegralMatrix(1,[0],[1],[0],0,"min",[new([0],[4],2,2)]);
        if(MatrixModular.Produce(power)!=null)throw new Exception("prime power");
        Console.WriteLine(JsonSerializer.Serialize(new{checks,knownMisses=2,valid=true}));
    }
}
