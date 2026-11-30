using System.Diagnostics;
using System.Text.Json;
internal static class GapComponentStudy
{
    // Bridge tasks first, then groups. Capacity-infeasible arcs encode missing assignment choices.
    internal static IntegralMatrix Model(int seed,int r,int t,int family){
        var m=GapCertifiedTree.Model(seed,r,t);var rng=new Random(seed+17);
        if(family==0)return m;
        for(int i=0;i<r;i++){
            long cap=t<=4?3:8;var a=new long[t];
            for(int j=0;j<t;j++){
                bool allowed=family==1?i%2==j%2: j<2||i%2==j%2;
                a[j]=allowed?rng.Next(1,5):cap+1;
                if(family==3&&allowed&&j%4==0)a[j]=0;
            }
            var idx=Enumerable.Range(0,t).Where(j=>a[j]>0).ToArray();
            m.Rows[i]=new(idx.Select(j=>i*t+j).ToArray(),idx.Select(j=>a[j]).ToArray(),0,cap);
        }
        return m;
    }
    internal static void Run(bool audit){
        int count=audit?96:48;long masks=0;int records=0,formal=0,rejected=0;
        for(int h=0;h<count;h++){
            int r=audit?3:4,t=audit?4:h%2==0?12:20,family=(h/2)%4;
            var m=Model((audit?4020101:4050101)+h,r,t,family);
            var b=GapBound.Produce(m,r,t);var x=GapPrimal.Construct(m,r,t,b,true);var f=GapCombined.Produce(m,GapCapacityBound.Produce(m,b),x);
            long? exact=null;
            if(audit){
                long best=0;for(int mask=0;mask<1<<m.N;mask++){masks++;var bits=Enumerable.Range(0,m.N).Select(k=>(long)((mask>>k)&1)).ToArray();if(m.Rows.Any(row=>row.Index.Select((k,j)=>row.Coeff[j]*bits[k]).Sum()>row.U))continue;best=Math.Max(best,MatrixAdmission.Value(m,bits));}exact=best;
            }else{
                var native=MatrixReference.Highs(m);if(native.Status=="Optimal"&&native.Value.HasValue)exact=-native.Value.Value;
            }
            foreach(int budget in audit?new[]{5,8192}:new[]{1024}){
                for(int q=0;q<3;q++){
                    int arm=(h+q)%3;long start=Stopwatch.GetTimestamp();GapTreeProof p;object proof;int components=0,work=0,dynamic=0,hits=0;
                    if(arm==0){var a=GapHybridDfs.Solve(m,f,budget,true,true,true);GapHybridDfs.Verify(m,a);p=a.Proof;proof=a;hits=a.Hits;}
                    else{var a=GapComponentTree.Solve(m,f,budget,true,true,arm==2,true);GapComponentTree.Verify(m,a);p=a.Proof;proof=a;components=a.Components;work=a.ComponentWork;dynamic=a.Dynamic;hits=a.Hits;
                        if(audit&&budget==8192){
                            void Reject(GapComponentTreeProof bad){bool ok=false;try{GapComponentTree.Verify(m,bad);}catch{ok=true;}if(!ok)throw new Exception("tamper");rejected++;}
                            Reject(a with{Proof=p with{Upper=p.Upper+1}});Reject(a with{Components=a.Components+1});Reject(a with{Proof=p with{Tree=[4]}});
                        }
                    }
                    int bytes=JsonSerializer.SerializeToUtf8Bytes(proof,CertifiedQuotient.Json).Length;double ms=(Stopwatch.GetTimestamp()-start)*1000d/Stopwatch.Frequency;
                    if(exact.HasValue&&(p.Lower>exact||p.Upper<exact||audit&&budget==8192&&p.Lower!=p.Upper))throw new Exception("oracle");
                    records++;if(p.Lower==p.Upper)formal++;
                    Console.WriteLine(JsonSerializer.Serialize(new{kind="case",h,family,r,t,budget,arm=new[]{"hybrid","decompose","combined"}[arm],lower=p.Lower,upper=p.Upper,formal=p.Lower==p.Upper,nodes=p.Tree.Length,components,work,dynamic,hits,ms,bytes,exact,m,proof},CertifiedQuotient.Json));
                }
            }
        }
        Console.WriteLine(JsonSerializer.Serialize(new{kind="summary",cases=count,records,formal,masks,rejected,valid=true}));
    }
    internal static void Replay(string a,string s){
        int records=0;foreach(string file in new[]{a,s})foreach(string l in File.ReadLines(file)){
            using var d=JsonDocument.Parse(l);var e=d.RootElement;if(e.GetProperty("kind").GetString()=="summary")continue;
            var m=e.GetProperty("m").Deserialize<IntegralMatrix>(CertifiedQuotient.Json)!;GapTreeProof p;
            if(e.GetProperty("arm").GetString()=="hybrid"){var q=e.GetProperty("proof").Deserialize<GapHybridProof>(CertifiedQuotient.Json)!;GapHybridDfs.Verify(m,q);p=q.Proof;}
            else{var q=e.GetProperty("proof").Deserialize<GapComponentTreeProof>(CertifiedQuotient.Json)!;GapComponentTree.Verify(m,q);p=q.Proof;}
            if(p.Lower!=e.GetProperty("lower").GetInt64()||p.Upper!=e.GetProperty("upper").GetInt64())throw new Exception("archive");records++;
        }
        if(records!=720)throw new Exception("coverage");
        Console.WriteLine(JsonSerializer.Serialize(new{records,valid=true}));
    }
}
