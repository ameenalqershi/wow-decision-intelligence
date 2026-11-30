using System.Text.Json;
using System.Diagnostics;
internal record GapCombinedProof(GapCapacityCertificate Bound,long[] Incumbent,long Lower,int[] Excluded);
internal record GapTreeProof(string Digest,GapCombinedProof Filter,long[] Witness,long Lower,long Upper,byte[] Tree);
internal static class GapCombined
{
    internal static GapCombinedProof Produce(IntegralMatrix m,GapCapacityCertificate b,long[] incumbent){
        long lower=MatrixAdmission.Value(m,incumbent);GapCapacityBound.Verify(m,b);
        int r=b.Resources,t=b.Tasks;const long D=GapUpperVerifier.D;
        long[] a=new long[m.N];var q=new Int128[m.N];var z=new Int128[t];Int128 total=0;
        for(int i=0;i<r;i++){
            var row=m.Rows[i];long l=b.Multipliers[i];total+=(Int128)l*row.U;
            for(int k=0;k<row.Index.Length;k++)a[row.Index[k]]=row.Coeff[k];
            for(int j=0;j<t;j++){int k=i*t+j;q[k]=(Int128)D*m.Cost[k]-(Int128)l*a[k];if(a[k]<=row.U)z[j]=Int128.Max(z[j],q[k]);}
        }
        foreach(var v in z)total+=v;
        var excluded=Enumerable.Range(0,m.N).Where(k=>a[k]>m.Rows[k/t].U||total-z[k%t]+q[k]<(Int128)D*lower).ToArray();
        return new(b,incumbent.ToArray(),lower,excluded);
    }
    internal static void Verify(IntegralMatrix m,GapCombinedProof p){
        GapCapacityBound.Verify(m,p.Bound);
        if(MatrixAdmission.Value(m,p.Incumbent)!=p.Lower||p.Lower>p.Bound.Upper||p.Excluded.Length>m.N)throw new Exception("incumbent");
        int r=p.Bound.Resources,t=p.Bound.Tasks;const long D=GapUpperVerifier.D;
        var maps=m.Rows.Take(r).Select(row=>row.Index.Select((k,j)=>(k,a:row.Coeff[j])).ToDictionary(x=>x.k,x=>x.a)).ToArray();
        var maxima=new Int128[t];Int128 total=0;
        Int128 Q(int i,int j)=>(Int128)D*m.Cost[i*t+j]-(Int128)p.Bound.Multipliers[i]*maps[i].GetValueOrDefault(i*t+j);
        for(int i=0;i<r;i++)total+=(Int128)p.Bound.Multipliers[i]*m.Rows[i].U;
        for(int j=0;j<t;j++){for(int i=0;i<r;i++)if(maps[i].GetValueOrDefault(i*t+j)<=m.Rows[i].U)maxima[j]=Int128.Max(maxima[j],Q(i,j));total+=maxima[j];}
        int prev=-1;foreach(int k in p.Excluded){
            if(k<=prev||k>=m.N||p.Incumbent[k]!=0)throw new Exception("exclusion");
            int i=k/t,j=k%t;
            if(maps[i].GetValueOrDefault(k)<=m.Rows[i].U&&total-maxima[j]+Q(i,j)>=(Int128)D*p.Lower)throw new Exception("unsafe exclusion");
            prev=k;
        }
    }
}
internal static class GapCertifiedTree
{
    internal const int MaxNodes=8192;
    private static void Admit(IntegralMatrix m,GapCombinedProof f){
        if(f.Bound.Resources<1||f.Bound.Resources>8||f.Bound.Tasks<1||f.Bound.Tasks>32||m.N>256)throw new ArgumentException("tree envelope");
        GapCombined.Verify(m,f);
    }
    internal static GapTreeProof Solve(IntegralMatrix m,GapCombinedProof f,int budget,Func<bool>? stop=null){
        Admit(m,f);if(budget<1||budget>MaxNodes)throw new ArgumentException("node budget");
        int r=f.Bound.Resources,t=f.Bound.Tasks;const long D=GapUpperVerifier.D;
        var loads=new long[m.N];for(int i=0;i<r;i++)for(int k=0;k<m.Rows[i].Index.Length;k++)loads[m.Rows[i].Index[k]]=m.Rows[i].Coeff[k];
        var forbidden=new bool[m.N];foreach(int k in f.Excluded)forbidden[k]=true;
        var residual=m.Rows.Take(r).Select(row=>row.U).ToArray();var l=f.Bound.Multipliers;
        var witness=f.Incumbent.ToArray();var x=new long[m.N];long best=f.Lower,frontier=0;var tree=new List<byte>();
        long Bound(int j,long value){
            Int128 a=(Int128)D*value,b=a;
            for(int i=0;i<r;i++)a+=(Int128)l[i]*residual[i];
            for(int s=j;s<t;s++){
                Int128 max=0,zero=0;
                for(int i=0;i<r;i++){
                    int k=i*t+s;if(forbidden[k]||loads[k]>residual[i])continue;
                    Int128 v=(Int128)D*m.Cost[k];zero=Int128.Max(zero,v);max=Int128.Max(max,v-(Int128)l[i]*loads[k]);
                }
                a+=max;b+=zero;
            }return checked((long)(Int128.Min(a,b)/D));
        }
        void Visit(int j,long value,int reserved){
            long upper=Bound(j,value);
            if(j==t&&value>best){best=value;witness=x.ToArray();}
            var children=new List<int>();
            if(j<t)for(int i=0;i<r;i++){int k=i*t+j;if(!forbidden[k]&&loads[k]<=residual[i])children.Add(i);}
            if(j<t)children.Add(-1);
            if(j==t||upper<=best||stop?.Invoke()==true||tree.Count+1+reserved+children.Count>budget){
                tree.Add(0);frontier=Math.Max(frontier,upper);return;
            }
            tree.Add(1);
            for(int h=0;h<children.Count;h++){
                int i=children[h];int reserve=reserved+children.Count-h-1;
                if(i<0)Visit(j+1,value,reserve);
                else{int k=i*t+j;x[k]=1;residual[i]-=loads[k];Visit(j+1,value+m.Cost[k],reserve);residual[i]+=loads[k];x[k]=0;}
            }
        }
        Visit(0,0,0);
        return new(f.Bound.Digest,f,witness,best,Math.Max(best,frontier),tree.ToArray());
    }
    // Independent recursive partition replay. Never trusts producer bounds or branch counts.
    internal static long Verify(IntegralMatrix m,GapTreeProof p,Func<bool>? stop=null){
        Admit(m,p.Filter);
        if(p.Digest!=MatrixAdmission.Digest(m)||p.Tree.Length<1||p.Tree.Length>MaxNodes||MatrixAdmission.Value(m,p.Witness)!=p.Lower||p.Lower<p.Filter.Lower)throw new Exception("tree binding");
        int r=p.Filter.Bound.Resources,t=p.Filter.Bound.Tasks;const long D=GapUpperVerifier.D;
        var loads=m.Rows.Take(r).Select(row=>row.Index.Select((k,j)=>(k,a:row.Coeff[j])).ToDictionary(x=>x.k,x=>x.a)).ToArray();
        var excluded=p.Filter.Excluded.ToHashSet();
        var remain=m.Rows.Take(r).Select(row=>row.U).ToArray();
        long max=p.Lower;int cursor=0;
        void Read(int task,long value){
            if(stop?.Invoke()==true)throw new OperationCanceledException();
            if(cursor>=p.Tree.Length)throw new Exception("truncated tree");
            byte tag=p.Tree[cursor++];
            if(tag==0){
                Int128 priced=(Int128)D*value,unpriced=priced;
                for(int i=0;i<r;i++)priced+=(Int128)remain[i]*p.Filter.Bound.Multipliers[i];
                for(int j=task;j<t;j++){
                    Int128 a=0,b=0;
                    for(int i=0;i<r;i++){
                        int k=i*t+j;long load=loads[i].GetValueOrDefault(k);
                        if(excluded.Contains(k)||load>remain[i])continue;
                        Int128 v=(Int128)D*m.Cost[k];a=Int128.Max(a,v-load*(Int128)p.Filter.Bound.Multipliers[i]);b=Int128.Max(b,v);
                    }priced+=a;unpriced+=b;
                }
                max=Math.Max(max,checked((long)(Int128.Min(priced,unpriced)/D)));return;
            }
            if(tag!=1||task==t)throw new Exception("invalid split");
            for(int i=0;i<r;i++){
                int k=i*t+task;long load=loads[i].GetValueOrDefault(k);
                if(excluded.Contains(k)||load>remain[i])continue;
                remain[i]-=load;Read(task+1,value+m.Cost[k]);remain[i]+=load;
            }
            Read(task+1,value);
        }
        Read(0,0);
        if(cursor!=p.Tree.Length||max!=p.Upper||p.Upper>p.Filter.Bound.Upper||p.Filter.Excluded.Any(k=>p.Witness[k]!=0))throw new Exception("tree coverage/bound");
        return max;
    }
    internal static IntegralMatrix Model(int seed,int r,int t){
        var rng=new Random(seed);var rows=new List<WeightedRow>();int n=r*t;
        for(int i=0;i<r;i++){
            long[] a=Enumerable.Range(0,t).Select(_=>(long)rng.Next(0,10)).ToArray();var idx=Enumerable.Range(0,t).Where(j=>a[j]>0).ToArray();
            rows.Add(new(idx.Select(j=>i*t+j).ToArray(),idx.Select(j=>a[j]).ToArray(),0,rng.Next(0,t*3+1)));
        }
        for(int j=0;j<t;j++)rows.Add(new(Enumerable.Range(0,r).Select(i=>i*t+j).ToArray(),Enumerable.Repeat(1L,r).ToArray(),0,1));
        return new(n,new long[n],Enumerable.Repeat(1L,n).ToArray(),Enumerable.Range(0,n).Select(_=>(long)(seed%8==0?1:rng.Next(0,40))).ToArray(),0,"max",rows.ToArray());
    }
    internal static void Audit(){
        int cases=0,closed=0,partial=0,tighter=0,improved=0,excluded=0,rejected=0,optimalVectors=0,cancelled=0;long masks=0;
        for(int h=0;h<96;h++){
            var m=Model(3660101+h,3,4);var b=GapBound.Produce(m,3,4);var x=GapPrimal.Construct(m,3,4,b,true);var cap=GapCapacityBound.Produce(m,b);var f=GapCombined.Produce(m,cap,x);GapCombined.Verify(m,f);
            long optimum=-1;var opts=new List<long[]>();
            for(int mask=0;mask<1<<m.N;mask++){
                masks++;var bits=Enumerable.Range(0,m.N).Select(i=>(long)((mask>>i)&1)).ToArray();
                if(m.Rows.Any(row=>row.Index.Select((i,k)=>row.Coeff[k]*bits[i]).Sum()>row.U))continue;
                long v=MatrixAdmission.Value(m,bits);if(v>optimum){optimum=v;opts.Clear();}if(v==optimum)opts.Add(bits);
            }
            if(opts.Any(o=>f.Excluded.Any(k=>o[k]!=0)))throw new Exception("lost optimum");
            optimalVectors+=opts.Count;excluded+=f.Excluded.Length;
            var p=Solve(m,f,MaxNodes);Verify(m,p);if(p.Lower!=optimum||p.Upper!=optimum)throw new Exception("full enumeration");
            var small=Solve(m,f,5);Verify(m,small);if(small.Lower>optimum||small.Upper<optimum)throw new Exception("partial");
            var stop=Solve(m,f,MaxNodes,()=>true);Verify(m,stop);if(stop.Tree.Length!=1||stop.Lower>optimum||stop.Upper<optimum)throw new Exception("stop");
            if(small.Lower==small.Upper)closed++;else partial++;if(p.Upper<cap.Upper)tighter++;if(p.Lower>f.Lower)improved++;cancelled++;
            void Reject(GapTreeProof bad){bool ok=false;try{Verify(m,bad);}catch{ok=true;}if(!ok)throw new Exception("tamper");rejected++;}
            Reject(p with{Upper=p.Upper+1});Reject(p with{Tree=p.Tree.SkipLast(1).ToArray()});Reject(p with{Tree=p.Tree.Append((byte)0).ToArray()});Reject(p with{Tree=[2]});Reject(p with{Digest="wrong"});
            cases++;Console.WriteLine(JsonSerializer.Serialize(new{kind="case",h,m,p,small,stop,optimum,optima=opts.Count},CertifiedQuotient.Json));
        }
        Console.WriteLine(JsonSerializer.Serialize(new{kind="summary",cases,masks,closed,partial,tighter,improved,excluded,rejected,optimalVectors,cancelled,valid=true}));
    }
    internal static void Study(){
        foreach(int tasks in new[]{12,20,32})for(int h=0;h<12;h++){
            var m=Model(3690101+h,3,tasks);var b=GapBound.Produce(m,3,tasks);var x=GapPrimal.Construct(m,3,tasks,b,true);var cap=GapCapacityBound.Produce(m,b);var f=GapCombined.Produce(m,cap,x);
            var native=MatrixReference.Highs(m);long? reference=native.Value.HasValue?-native.Value.Value:null;
            foreach(int budget in new[]{128,1024,MaxNodes}){
                long s=Stopwatch.GetTimestamp();var p=Solve(m,f,budget);Verify(m,p);var bytes=JsonSerializer.SerializeToUtf8Bytes(p,CertifiedQuotient.Json);
                double ms=(Stopwatch.GetTimestamp()-s)*1000d/Stopwatch.Frequency;
                if(reference.HasValue&&(reference>p.Upper||native.Status=="Optimal"&&reference<p.Lower))throw new Exception("reference");
                Console.WriteLine(JsonSerializer.Serialize(new{tasks,h,budget,initial=f.Lower,initialUpper=cap.Upper,lower=p.Lower,upper=p.Upper,formal=p.Lower==p.Upper,native=native.Status,reference,nodes=p.Tree.Length,ms,bytes=bytes.Length,m,p},CertifiedQuotient.Json));
            }
        }
    }
}
