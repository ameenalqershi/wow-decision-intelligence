using System.Diagnostics;
using System.Text.Json;
internal static class LaminarStudy
{
    internal static IntegralMatrix Model(int seed,int n,string family,int rev)
    {
        var rng=new Random(seed);int leaf=n/8;var rows=new List<WeightedRow>();
        void Add(int start,int length,long l,long u)=>rows.Add(new(Enumerable.Range(start,length).ToArray(),Enumerable.Repeat(1L,length).ToArray(),l,u));
        for(int i=0;i<n;i+=leaf)Add(i,leaf,leaf/4,Math.Max(1,leaf*3/4));
        for(int i=0;i<n;i+=leaf*2)Add(i,leaf*2,leaf/2,leaf);
        Add(0,n,family=="infeasible"?n*3/4:n/4,n*3/4);
        if(family=="crossing")Add(leaf/2,leaf,0,leaf/2);
        if(family=="duplicate")Add(0,leaf,0,leaf);
        if(family=="weighted"){var r=rows[0];r.Coeff[0]=2;}
        var cost=Enumerable.Range(0,n).Select(_=>(long)rng.Next(-40,41)).ToArray();cost[rev%n]+=rev;
        return new(n,new long[n],Enumerable.Repeat(1L,n).ToArray(),cost,seed%17-8,rev==1?"max":"min",rows.OrderBy(_=>rng.Next()).Select(r=>r with{Index=r.Index.Reverse().ToArray()}).ToArray());
    }
    internal static void Run()
    {
        string[] arms=["CP-SAT","HiGHS","G24","laminar"];
        foreach(string family in new[]{"nested","infeasible","crossing","duplicate","weighted"})
        for(int h=0;h<12;h++)for(int rev=0;rev<2;rev++){
            int seed=3300101+h;var m=Model(seed,128,family,rev);
            var answers=new List<(string Status,long? Value,long[]? X)>();
            for(int j=0;j<4;j++){
                string arm=arms[(h+rev+j)%4];long start=Stopwatch.GetTimestamp(),alloc=GC.GetAllocatedBytesForCurrentThread();
                string status,route;long? value;long[]? x;bool formal=false;byte[] bytes;
                if(arm=="laminar"){
                    var e=LaminarReduction.Solve(m);
                    if(e!=null){LaminarVerifier.Replay(e);status=e.Status;value=e.Value;x=e.X;formal=true;route="laminar";bytes=JsonSerializer.SerializeToUtf8Bytes(e,CertifiedQuotient.Json);}
                    else{var b=new MatrixDispatcher(preserveNetworkRows:true).Decide(m,new());MatrixVerifier.Replay(b);status=b.Status;value=b.Value;x=b.X;formal=b.Assurance.StartsWith("Proven");route="fallback/"+b.Route;bytes=JsonSerializer.SerializeToUtf8Bytes(b,CertifiedQuotient.Json);}
                }else{
                    MatrixEvidence e;
                    if(arm=="G24")e=new MatrixDispatcher(preserveNetworkRows:true).Decide(m,new());
                    else{var copy=MatrixAdmission.Snapshot(m);MatrixAdmission.Check(copy);e=MatrixStudy.Wrap(copy,MatrixAdmission.Digest(copy),arm,arm=="HiGHS"?MatrixReference.Highs(copy):MatrixDispatcher.Original(copy));}
                    MatrixVerifier.Replay(e);status=e.Status;value=e.Value;x=e.X;formal=e.Assurance.StartsWith("Proven");route=e.Route;bytes=JsonSerializer.SerializeToUtf8Bytes(e,CertifiedQuotient.Json);
                }
                long ticks=Stopwatch.GetTimestamp()-start;answers.Add((status,value,x));
                Console.WriteLine(JsonSerializer.Serialize(new{family,seed,rev,arm,status,value,formal,route,digest=MatrixAdmission.Digest(m),ticks,frequency=Stopwatch.Frequency,bytes=GC.GetAllocatedBytesForCurrentThread()-alloc,evidenceBytes=bytes.Length}));
            }
            foreach(var a in answers)foreach(var b in answers)if(a.Status=="Optimal"&&b.Status=="Optimal"&&a.Value!=b.Value||a.Status=="Infeasible"&&b.X!=null||a.Status=="Optimal"&&b.Value.HasValue&&(m.Sense=="min"?b.Value<a.Value:b.Value>a.Value))throw new Exception("disagreement");
        }
    }
    internal static void Audit()
    {
        int cases=0,reject=0,abstain=0,infeasible=0;long masks=0;
        for(int h=0;h<96;h++){
            var m=Model(3330101+h,8,h%3==0?"infeasible":"nested",h%2);
            long? best=null;for(int mask=0;mask<1<<m.N;mask++){
                masks++;long[] x=Enumerable.Range(0,m.N).Select(i=>(long)((mask>>i)&1)).ToArray();
                if(m.Rows.Any(r=>{long v=r.Index.Select((i,j)=>r.Coeff[j]*x[i]).Sum();return v<r.L||v>r.U;}))continue;
                long z=MatrixAdmission.Value(m,x);if(best==null||(m.Sense=="min"?z<best:z>best))best=z;
            }
            var e=LaminarReduction.Solve(m)??throw new Exception("admission");LaminarVerifier.Replay(e);
            if(e.Value!=best||e.Status!=(best.HasValue?"Optimal":"Infeasible"))throw new Exception("exhaustive");
            var hi=MatrixReference.Highs(m);long? hv=hi.Value.HasValue?m.Offset+(m.Sense=="min"?hi.Value.Value:-hi.Value.Value):null;if(hi.Status!=e.Status||hv!=best)throw new Exception("highs");
            cases++;if(best==null)infeasible++;
            void Reject(LaminarEvidence bad){bool r=false;try{LaminarVerifier.Replay(bad);}catch{r=true;}if(!r)throw new Exception("forgery");reject++;}
            var p=e.Proof!;var o=p.Owner.ToArray();o[0]=m.Rows.Length;Reject(e with{Proof=p with{Owner=o}});
            var par=p.Parent.ToArray();par[0]=0;Reject(e with{Proof=p with{Parent=par}});
            Reject(e with{Digest="wrong"});
            var changed=m with{Rows=m.Rows.Append(new WeightedRow([0,3],[1,1],0,1)).ToArray()};string d=MatrixAdmission.Digest(changed);
            Reject(e with{Source=changed,Digest=d,Proof=p with{Digest=d}});
            foreach(string f in new[]{"crossing","duplicate","weighted"}){var bad=Model(3330101+h,16,f,0);if(LaminarReduction.Solve(bad)!=null)throw new Exception("unsafe admission");abstain++;}
            Console.WriteLine(JsonSerializer.Serialize(new{kind="case",h,e,expected=best,highs=hi},CertifiedQuotient.Json));
        }
        Console.WriteLine(JsonSerializer.Serialize(new{kind="summary",cases,masks,infeasible,reject,abstain,valid=true}));
    }
}
