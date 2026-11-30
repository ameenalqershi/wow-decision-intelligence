using System.Diagnostics;
using System.Text.Json;
internal record GapHybridProof(GapTreeProof Proof,bool Clamp,int Direct,int Hits,int Scans);
internal static class GapHybridDfs
{
    private static void Admit(IntegralMatrix m,GapCombinedProof f){
        if(m.N>256||f.Bound.Resources is <1 or >8||f.Bound.Tasks is <1 or >32)throw new ArgumentException("envelope");
        GapCombined.Verify(m,f);
    }
    internal static GapHybridProof Solve(IntegralMatrix m,GapCombinedProof f,int budget,bool direct,bool clamp,bool memo){
        Admit(m,f);if(budget<1||budget>8192)throw new ArgumentException("budget");
        int r=f.Bound.Resources,t=f.Bound.Tasks;const long D=GapUpperVerifier.D;
        var a=new long[m.N];var q=new Int128[m.N];var blocked=new bool[m.N];foreach(int k in f.Excluded)blocked[k]=true;
        for(int i=0;i<r;i++){
            var row=m.Rows[i];for(int k=0;k<row.Index.Length;k++)a[row.Index[k]]=row.Coeff[k];
            for(int j=0;j<t;j++){int k=i*t+j;q[k]=(Int128)D*m.Cost[k]-(Int128)f.Bound.Multipliers[i]*a[k];}
        }
        var suffix=new long[t+1,r];for(int j=t-1;j>=0;j--)for(int i=0;i<r;i++)suffix[j,i]=suffix[j+1,i]+(blocked[i*t+j]?0:a[i*t+j]);
        var remain=m.Rows.Take(r).Select(row=>row.U).ToArray();
        var cache=new Dictionary<string,long>(StringComparer.Ordinal);int hits=0,scans=0,closures=0;
        var tree=new List<byte>();var x=new long[m.N];var witness=f.Incumbent.ToArray();long best=f.Lower,frontier=0;
        long R(int j,int i)=>clamp?Math.Min(remain[i],suffix[j,i]):remain[i];
        long Bound(int j){
            string? key=memo?j+":"+string.Join(",",Enumerable.Range(0,r).Select(i=>R(j,i))):null;
            if(key!=null&&cache.TryGetValue(key,out long cached)){hits++;return cached;}
            scans++;Int128 priced=0,plain=0;
            for(int i=0;i<r;i++)priced+=(Int128)f.Bound.Multipliers[i]*R(j,i);
            for(int s=j;s<t;s++){Int128 z=0,u=0;for(int i=0;i<r;i++){int k=i*t+s;if(blocked[k]||a[k]>R(j,i))continue;z=Int128.Max(z,q[k]);u=Int128.Max(u,(Int128)D*m.Cost[k]);}priced+=z;plain+=u;}
            long b=checked((long)(Int128.Min(priced,plain)/D));if(key!=null)cache.Add(key,b);return b;
        }
        bool Direct(int j,long value,out long v){
            var use=new long[r];var picks=new int[t-j];v=value;
            for(int s=j;s<t;s++){
                int k0=-1;for(int i=0;i<r;i++){int k=i*t+s;if(blocked[k]||a[k]>remain[i]||m.Cost[k]<=0)continue;if(k0<0||m.Cost[k]>m.Cost[k0])k0=k;}
                picks[s-j]=k0;if(k0>=0){use[k0/t]+=a[k0];v+=m.Cost[k0];}
            }
            if(use.Where((v,i)=>v>remain[i]).Any())return false;
            if(v>best){best=v;witness=x.ToArray();foreach(int k in picks)if(k>=0)witness[k]=1;}return true;
        }
        void Visit(int j,long value,int reserved){
            long upper=value+Bound(j);
            if(j==t&&value>best){best=value;witness=x.ToArray();}
            if(direct&&j<t&&upper>best&&Direct(j,value,out long exact)){tree.Add(2);closures++;frontier=Math.Max(frontier,exact);return;}
            var children=new List<int>();if(j<t){for(int i=0;i<r;i++){int k=i*t+j;if(!blocked[k]&&a[k]<=remain[i])children.Add(i);}children.Add(-1);}
            if(j==t||upper<=best||tree.Count+1+reserved+children.Count>budget){tree.Add(0);frontier=Math.Max(frontier,upper);return;}
            tree.Add(1);for(int h=0;h<children.Count;h++){int i=children[h],reserve=reserved+children.Count-h-1;if(i<0)Visit(j+1,value,reserve);else{int k=i*t+j;x[k]=1;remain[i]-=a[k];Visit(j+1,value+m.Cost[k],reserve);remain[i]+=a[k];x[k]=0;}}
        }
        Visit(0,0,0);
        return new(new(f.Bound.Digest,f,witness,best,Math.Max(best,frontier),tree.ToArray()),clamp,closures,hits,scans);
    }
    internal static long Verify(IntegralMatrix m,GapHybridProof h){
        var p=h.Proof;Admit(m,p.Filter);var f=p.Filter;
        if(p.Digest!=MatrixAdmission.Digest(m)||p.Tree.Length is <1 or >8192||MatrixAdmission.Value(m,p.Witness)!=p.Lower||p.Lower<f.Lower||f.Excluded.Any(k=>p.Witness[k]!=0))throw new Exception("binding");
        int r=f.Bound.Resources,t=f.Bound.Tasks;const long D=GapUpperVerifier.D;
        var maps=m.Rows.Take(r).Select(row=>row.Index.Select((k,j)=>(k,a:row.Coeff[j])).ToDictionary(x=>x.k,x=>x.a)).ToArray();var excluded=f.Excluded.ToHashSet();
        long Load(int i,int j)=>maps[i].GetValueOrDefault(i*t+j);
        var sum=new long[t+1,r];for(int j=t-1;j>=0;j--)for(int i=0;i<r;i++)sum[j,i]=sum[j+1,i]+(excluded.Contains(i*t+j)?0:Load(i,j));
        var remain=m.Rows.Take(r).Select(row=>row.U).ToArray();int cursor=0,closures=0;long max=p.Lower;
        void Read(int j,long value){
            if(cursor>=p.Tree.Length)throw new Exception("truncated");byte tag=p.Tree[cursor++];
            if(tag is 0 or 2){
                var use=new long[r];Int128 priced=(Int128)D*value,plain=priced;
                long R(int i)=>h.Clamp?Math.Min(remain[i],sum[j,i]):remain[i];
                for(int i=0;i<r;i++)priced+=(Int128)f.Bound.Multipliers[i]*R(i);
                for(int s=j;s<t;s++){
                    long v=0;int pick=-1;Int128 z=0;
                    for(int i=0;i<r;i++){int k=i*t+s;long a=Load(i,s);if(excluded.Contains(k)||a>R(i))continue;if(m.Cost[k]>v){v=m.Cost[k];pick=i;}z=Int128.Max(z,(Int128)D*m.Cost[k]-(Int128)f.Bound.Multipliers[i]*a);}
                    if(pick>=0)use[pick]+=Load(pick,s);priced+=z;plain+=(Int128)D*v;
                }
                if(tag==2){if(j==t||use.Where((v,i)=>v>remain[i]).Any())throw new Exception("false direct");closures++;}
                max=Math.Max(max,checked((long)((tag==2?plain:Int128.Min(priced,plain))/D)));return;
            }
            if(tag!=1||j==t)throw new Exception("split");
            for(int i=0;i<r;i++){int k=i*t+j;long a=Load(i,j);if(excluded.Contains(k)||a>remain[i])continue;remain[i]-=a;Read(j+1,value+m.Cost[k]);remain[i]+=a;}
            Read(j+1,value);
        }
        Read(0,0);
        if(cursor!=p.Tree.Length||max!=p.Upper||max>f.Bound.Upper||closures!=h.Direct)throw new Exception("coverage");
        return max;
    }
    private static GapHybridProof Candidate(IntegralMatrix m,GapCombinedProof f,int budget,int arm)=>Solve(m,f,budget,arm is 2 or 4,arm is 3 or 4,arm==4);
    internal static void Audit(){
        int cases=0,rejected=0,closures=0,hits=0,partial=0;long masks=0;
        for(int h=0;h<96;h++){
            var m=GapCertifiedTree.Model(3960101+h,3,4);var b=GapBound.Produce(m,3,4);var x=GapPrimal.Construct(m,3,4,b,true);var f=GapCombined.Produce(m,GapCapacityBound.Produce(m,b),x);
            long optimum=0;for(int mask=0;mask<1<<m.N;mask++){masks++;var bits=Enumerable.Range(0,m.N).Select(k=>(long)((mask>>k)&1)).ToArray();if(m.Rows.Any(row=>row.Index.Select((k,j)=>row.Coeff[j]*bits[k]).Sum()>row.U))continue;optimum=Math.Max(optimum,MatrixAdmission.Value(m,bits));}
            var baseline=GapCertifiedTree.Solve(m,f,8192);GapCertifiedTree.Verify(m,baseline);
            for(int arm=1;arm<=4;arm++){
                var p=Candidate(m,f,8192,arm);Verify(m,p);var s=Candidate(m,f,5,arm);Verify(m,s);
                if(p.Proof.Lower!=optimum||p.Proof.Upper!=optimum||s.Proof.Lower>optimum||s.Proof.Upper<optimum)throw new Exception("oracle");
                if(arm==1&&(!baseline.Tree.SequenceEqual(p.Proof.Tree)||baseline.Lower!=p.Proof.Lower||baseline.Upper!=p.Proof.Upper))throw new Exception("dense equivalence");
                if(s.Proof.Lower<s.Proof.Upper)partial++;closures+=p.Direct;hits+=p.Hits;
                void Reject(GapHybridProof bad){bool ok=false;try{Verify(m,bad);}catch{ok=true;}if(!ok)throw new Exception("tamper");rejected++;}
                Reject(p with{Proof=p.Proof with{Upper=p.Proof.Upper+1}});Reject(p with{Proof=p.Proof with{Tree=p.Proof.Tree.Append((byte)0).ToArray()}});Reject(p with{Proof=p.Proof with{Tree=[3]}});
                Console.WriteLine(JsonSerializer.Serialize(new{kind="case",h,arm,m,p,s,optimum},CertifiedQuotient.Json));
            }cases++;
        }
        Console.WriteLine(JsonSerializer.Serialize(new{kind="summary",cases,masks,fullRecords=cases*4,partial,closures,hits,rejected,valid=true}));
    }
    internal static void Replay(string audit,string study){
        int full=0,small=0,medium=0,formal=0;
        foreach(string line in File.ReadLines(audit)){
            using var doc=JsonDocument.Parse(line);var e=doc.RootElement;if(e.GetProperty("kind").GetString()=="summary")continue;
            var m=e.GetProperty("m").Deserialize<IntegralMatrix>(CertifiedQuotient.Json)!;long optimum=e.GetProperty("optimum").GetInt64();
            foreach(string k in new[]{"p","s"}){
                var h=e.GetProperty(k).Deserialize<GapHybridProof>(CertifiedQuotient.Json)!;Verify(m,h);
                if(h.Proof.Lower>optimum||h.Proof.Upper<optimum||k=="p"&&h.Proof.Lower!=h.Proof.Upper)throw new Exception("audit replay");
                if(k=="p")full++;else small++;
            }
        }
        foreach(string line in File.ReadLines(study)){
            using var doc=JsonDocument.Parse(line);var e=doc.RootElement;var m=e.GetProperty("m").Deserialize<IntegralMatrix>(CertifiedQuotient.Json)!;GapTreeProof p;
            if(e.GetProperty("arm").GetString()=="tree"){p=e.GetProperty("proof").Deserialize<GapTreeProof>(CertifiedQuotient.Json)!;GapCertifiedTree.Verify(m,p);}
            else{var h=e.GetProperty("proof").Deserialize<GapHybridProof>(CertifiedQuotient.Json)!;Verify(m,h);p=h.Proof;}
            if(p.Lower!=e.GetProperty("lower").GetInt64()||p.Upper!=e.GetProperty("upper").GetInt64())throw new Exception("study replay");
            medium++;if(p.Lower==p.Upper)formal++;
        }
        if(full!=384||small!=384||medium!=180)throw new Exception("coverage");
        Console.WriteLine(JsonSerializer.Serialize(new{full,small,medium,formal,valid=true}));
    }
    internal static void Study(){
        for(int h=0;h<36;h++){
            int t=h<12?12:h<24?20:32;var m=GapCertifiedTree.Model(3990101+h,3,t);var b=GapBound.Produce(m,3,t);var x=GapPrimal.Construct(m,3,t,b,true);var f=GapCombined.Produce(m,GapCapacityBound.Produce(m,b),x);
            var native=MatrixReference.Highs(m);long? reference=native.Value.HasValue?-native.Value.Value:null;
            for(int a=0;a<5;a++){
                int arm=(a+h)%5;long start=Stopwatch.GetTimestamp();GapTreeProof p;object proof;int direct=0,hits=0,scans=0;
                if(arm==0){p=GapCertifiedTree.Solve(m,f,1024);GapCertifiedTree.Verify(m,p);proof=p;scans=p.Tree.Length;}
                else{var q=Candidate(m,f,1024,arm);Verify(m,q);p=q.Proof;proof=q;direct=q.Direct;hits=q.Hits;scans=q.Scans;}
                int bytes=JsonSerializer.SerializeToUtf8Bytes(proof,CertifiedQuotient.Json).Length;double ms=(Stopwatch.GetTimestamp()-start)*1000d/Stopwatch.Frequency;
                if(reference.HasValue&&(reference>p.Upper||native.Status=="Optimal"&&reference<p.Lower))throw new Exception("reference");
                Console.WriteLine(JsonSerializer.Serialize(new{h,t,arm=new[]{"tree","dense","direct","clamp","combined"}[arm],lower=p.Lower,upper=p.Upper,formal=p.Lower==p.Upper,nodes=p.Tree.Length,direct,hits,scans,ms,bytes,m,proof,native=native.Status,reference},CertifiedQuotient.Json));
            }
        }
    }
}
