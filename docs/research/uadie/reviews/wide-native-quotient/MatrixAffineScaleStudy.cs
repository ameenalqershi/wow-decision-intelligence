using System.Diagnostics;
using System.Text.Json;
internal static class MatrixAffineScaleStudy
{
    internal static IntegralMatrix RandomModel(int seed,int n,int family){
        var rnd=new Random(seed);
        var lo=Enumerable.Range(0,n).Select(_=>family%2==0?0L:(long)rnd.Next(-2,1)).ToArray();
        var hi=Enumerable.Range(0,n).Select(_=>family%2==0?1L:(long)rnd.Next(0,3)).ToArray();
        if(family==5)for(int k=0;k<n;k+=3)hi[k]=lo[k];
        var x=Enumerable.Range(0,n).Select(i=>(long)rnd.Next((int)lo[i],(int)hi[i]+1)).ToArray();
        var rows=new List<WeightedRow>();
        int count=family==7?0:rnd.Next(1,n+2);
        for(int j=0;j<count+3;j++){
            int len=rnd.Next(1,n+1);int[] ix=Enumerable.Range(0,n).OrderBy(_=>rnd.Next()).Take(len).Order().ToArray();
            long[] a=ix.Select(_=>{long v=rnd.Next(-5,6);return v==0?1:v;}).ToArray();
            if(family==6)for(int k=0;k<a.Length;k++)a[k]*=1L<<rnd.Next(0,20);
            long rhs=ix.Select((k,i)=>a[i]*x[k]).Sum();
            if(family==2&&j==0)rhs+=1;
            if(j<count)rows.Add(new(ix,a,rhs,rhs));
            else rows.Add(new(ix,a,rhs-rnd.Next(0,3),rhs+rnd.Next(1,4)));
        }
        if(family==3&&count>0){var r=rows[0];rows.Add(r with{L=r.L+1,U=r.U+1});}
        if(family==4&&count>0)rows.Add(rows[0]);
        return new(n,lo,hi,Enumerable.Range(0,n).Select(_=>(long)rnd.Next(-12,13)).ToArray(),rnd.Next(-10,11),seed%2==0?"min":"max",rows.ToArray());
    }
    internal static IntegralMatrix Structured(int seed,int n,int family){
        var m=MatrixAffineStudy.Model(seed,n,family%7);if(family>=4)return m;
        m=MatrixAffineStudy.Model(seed,n,1);var r=new Random(seed+23);var rows=m.Rows.ToList();
        if(family==3)return m;
        for(int j=0;j<n/4;j++){
            var a=new long[n];long shift=0;
            for(int k=0;k<n;k+=2){a[k]=a[k+1]=r.Next(-3,4);shift+=a[k];}
            if(family==1)a[(2*j)%n]++;
            if(family==2){a[(2*j)%n]++;a[(2*j+2)%n]--;}
            var ix=Enumerable.Range(0,n).Where(k=>a[k]!=0).ToArray();rows.Add(new(ix,ix.Select(k=>a[k]).ToArray(),shift-1,shift+1));
        }
        return m with{Rows=rows.ToArray()};
    }
    private static bool Feasible(IntegralMatrix m,long[] x){
        foreach(var row in m.Rows){Int128 v=0;for(int j=0;j<row.Index.Length;j++)v+=(Int128)row.Coeff[j]*x[row.Index[j]];if(v<row.L||v>row.U)return false;}return true;
    }
    internal static void Audit(){
        int cases=0,accepted=0,optimal=0,infeasible=0,abstain=0,rejected=0,legacyAccepted=0;long vectors=0,equivalence=0,feasible=0,ties=0;
        for(int h=0;h<1024;h++){
            int n=h%2==0?8:4+h%3;var m=RandomModel(4260101+h,n,h%8);
            var p=MatrixAffineFast.Produce(m);var b=MatrixAffineSide.Produce(m);
            if(b!=null){MatrixAffineSide.Verify(m,b);legacyAccepted++;}
            if(p!=null){MatrixAffineSide.Verify(m,p);accepted++;}else abstain++;
            if((b==null)!=(p==null)||b!=null&&p!=null&&(b.Inner.Status!=p.Inner.Status||b.Inner.Value!=p.Inner.Value))throw new Exception("legacy mismatch");
            long? best=null;int opts=0;var x=new long[n];
            void Visit(int d){
                if(d<n){for(long v=m.Lower[d];v<=m.Upper[d];v++){x[d]=v;Visit(d+1);}return;}
                vectors++;bool ok=Feasible(m,x);
                if(p!=null){equivalence++;if(ok!=Feasible(p.Reduced,x))throw new Exception("feasible set mismatch");}
                if(!ok)return;feasible++;long z=MatrixAdmission.Value(m,x);
                if(best==null||(m.Sense=="min"?z<best:z>best)){best=z;opts=1;}else if(z==best)opts++;
            }
            Visit(0);ties+=opts;
            if(p!=null){
                if(p.Inner.Value!=best||p.Inner.Status!=(best.HasValue?"Optimal":"Infeasible"))throw new Exception("oracle");
                if(best.HasValue)optimal++;else infeasible++;
                void Reject(AffineSideProof bad){bool ok=false;try{MatrixAffineSide.Verify(m,bad);}catch{ok=true;}if(!ok)throw new Exception("mutation accepted");rejected++;}
                Reject(p with{Digest="wrong"});Reject(p with{Pivots=p.Pivots.Append(-1).ToArray()});
                var q=MatrixAdmission.Snapshot(p.Reduced);q.Cost[0]++;Reject(p with{Reduced=q});
                Reject(p with{Inner=p.Inner with{Status=p.Inner.Status=="Optimal"?"Infeasible":"Optimal"}});
                if(p.Equalities.Length>0){var op=p.Equalities.ToArray();op[0]=op[0] with{A=0};Reject(p with{Equalities=op});}
                if(p.Sides.Length>0){var op=p.Sides.ToArray();op[0]=op[0] with{D=0};Reject(p with{Sides=op});}
            }
            cases++;Console.WriteLine(JsonSerializer.Serialize(new{kind="case",h,m,p,b,best,opts},CertifiedQuotient.Json));
        }
        Console.WriteLine(JsonSerializer.Serialize(new{kind="summary",cases,accepted,optimal,infeasible,abstain,rejected,legacyAccepted,vectors,equivalence,feasible,ties,valid=true}));
    }
    internal static void Study(){
        for(int h=0;h<240;h++){
            int n=h<192?new[]{24,48,96}[h/64]:16;int family=h%8;
            var m=h<192?Structured(4290101+h,n,family):RandomModel(4290101+h,n,family);
            for(int a=0;a<2;a++){
                int arm=(a+h)%2;long start=Stopwatch.GetTimestamp();var p=arm==0?MatrixAffineSide.Produce(m):MatrixAffineFast.Produce(m);
                double produce=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                start=Stopwatch.GetTimestamp();if(p!=null)MatrixAffineSide.Verify(m,p);
                double verify=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                start=Stopwatch.GetTimestamp();int bytes=JsonSerializer.SerializeToUtf8Bytes(new{m,p},CertifiedQuotient.Json).Length;
                double encode=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                Console.WriteLine(JsonSerializer.Serialize(new{kind="case",h,n,family,arm=arm==0?"legacy":"fast",accepted=p!=null,status=p?.Inner.Status,value=p?.Inner.Value,produce,verify,encode,ms=produce+verify+encode,bytes,m,p},CertifiedQuotient.Json));
            }
        }
    }
    internal static void Replay(string a,string b){
        int records=0,proofs=0,abstain=0;
        foreach(string f in new[]{a,b})foreach(string line in File.ReadLines(f)){
            using var d=JsonDocument.Parse(line);var e=d.RootElement;if(e.GetProperty("kind").GetString()!="case")continue;
            var m=e.GetProperty("m").Deserialize<IntegralMatrix>(CertifiedQuotient.Json)!;
            foreach(string k in f==a?new[]{"p","b"}:new[]{"p"}){
                var v=e.GetProperty(k);if(v.ValueKind==JsonValueKind.Null){abstain++;continue;}
                MatrixAffineSide.Verify(m,v.Deserialize<AffineSideProof>(CertifiedQuotient.Json)!);proofs++;
            }records++;
        }
        if(records!=1504)throw new Exception("coverage");
        Console.WriteLine(JsonSerializer.Serialize(new{records,proofs,abstain,valid=true}));
    }
}
