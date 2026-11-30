using System.Diagnostics;
using System.Text.Json;
internal record GapDagNode(int Task,long[] Residual,byte Tag,int[] Children);
internal record GapDagProof(string Digest,GapCombinedProof Filter,long[] Witness,long Lower,long Upper,GapDagNode[] Nodes);
internal static class GapResidualDag
{
    private const int Limit=8192;
    private static void Admit(IntegralMatrix m,GapCombinedProof f){
        if(m.N>256||f.Bound.Resources is <1 or >8||f.Bound.Tasks is <1 or >32)throw new ArgumentException("dag envelope");
        GapCombined.Verify(m,f);
    }
    internal static GapDagProof Solve(IntegralMatrix m,GapCombinedProof f,int budget){
        Admit(m,f);if(budget<1||budget>Limit)throw new ArgumentException("budget");
        int r=f.Bound.Resources,t=f.Bound.Tasks;const long D=GapUpperVerifier.D;
        var a=new long[m.N];var blocked=new bool[m.N];foreach(int k in f.Excluded)blocked[k]=true;
        for(int i=0;i<r;i++)for(int j=0;j<m.Rows[i].Index.Length;j++)a[m.Rows[i].Index[j]]=m.Rows[i].Coeff[j];
        var suffix=new long[t+1,r];for(int j=t-1;j>=0;j--)for(int i=0;i<r;i++)suffix[j,i]=suffix[j+1,i]+(blocked[i*t+j]?0:a[i*t+j]);
        long[] Canon(int j,long[] c)=>Enumerable.Range(0,r).Select(i=>Math.Min(c[i],suffix[j,i])).ToArray();
        string Key(int j,long[] c)=>j+":"+string.Join(",",c);
        var nodes=new List<GapDagNode>();var ids=new Dictionary<string,int>(StringComparer.Ordinal);
        int Add(int j,long[] c){string key=Key(j,c);if(ids.TryGetValue(key,out int id))return id;id=nodes.Count;ids.Add(key,id);nodes.Add(new(j,c,0,[]));return id;}
        int[] Direct(GapDagNode n){
            var use=new long[r];var picks=new int[t-n.Task];
            for(int j=n.Task;j<t;j++){
                int best=-1;for(int i=0;i<r;i++){int k=i*t+j;if(blocked[k]||a[k]>n.Residual[i]||m.Cost[k]<=0)continue;if(best<0||m.Cost[k]>m.Cost[best*t+j])best=i;}
                picks[j-n.Task]=best;if(best>=0)use[best]+=a[best*t+j];
            }
            return use.Where((v,i)=>v>n.Residual[i]).Any()?[]:picks;
        }
        Add(0,Canon(0,m.Rows.Take(r).Select(row=>row.U).ToArray()));
        var direct=new Dictionary<int,int[]>();
        for(int id=0;id<nodes.Count;id++){
            var n=nodes[id];int j=n.Task;var picks=Direct(n);
            if(picks.Length==t-j){nodes[id]=n with{Tag=2};direct[id]=picks;continue;}
            var children=new List<long[]>();
            for(int i=0;i<r;i++){
                int k=i*t+j;if(blocked[k]||a[k]>n.Residual[i])continue;
                var c=n.Residual.ToArray();c[i]-=a[k];children.Add(Canon(j+1,c));
            }
            children.Add(Canon(j+1,n.Residual));
            int extra=children.Select(c=>Key(j+1,c)).Distinct().Count(k=>!ids.ContainsKey(k));
            if(nodes.Count+extra>budget)continue;
            nodes[id]=n with{Tag=1,Children=children.Select(c=>Add(j+1,c)).ToArray()};
        }
        var lower=new long[nodes.Count];var upper=new long[nodes.Count];var choice=Enumerable.Repeat(-1,nodes.Count).ToArray();
        foreach(int id in Enumerable.Range(0,nodes.Count).OrderByDescending(i=>nodes[i].Task)){
            var n=nodes[id];int j=n.Task;
            if(n.Tag==2){long v=0;var picks=direct[id];for(int k=0;k<picks.Length;k++)if(picks[k]>=0)v+=m.Cost[picks[k]*t+j+k];lower[id]=upper[id]=v;}
            else if(n.Tag==0){
                Int128 priced=0,unpriced=0;for(int i=0;i<r;i++)priced+=(Int128)f.Bound.Multipliers[i]*n.Residual[i];
                for(int s=j;s<t;s++){Int128 z=0,u=0;for(int i=0;i<r;i++){int k=i*t+s;if(blocked[k]||a[k]>n.Residual[i])continue;Int128 v=(Int128)D*m.Cost[k];z=Int128.Max(z,v-(Int128)f.Bound.Multipliers[i]*a[k]);u=Int128.Max(u,v);}priced+=z;unpriced+=u;}
                upper[id]=checked((long)(Int128.Min(priced,unpriced)/D));
            }else{
                int h=0;for(int i=0;i<=r;i++){
                    if(i<r&&(blocked[i*t+j]||a[i*t+j]>n.Residual[i]))continue;
                    int child=n.Children[h++];long v=i==r?0:m.Cost[i*t+j];
                    if(choice[id]<0||v+lower[child]>lower[id]){lower[id]=v+lower[child];choice[id]=i;}
                    upper[id]=Math.Max(upper[id],v+upper[child]);
                }
            }
        }
        var x=new long[m.N];int at=0;
        while(nodes[at].Tag==1){
            var n=nodes[at];int j=n.Task,i=choice[at],h=0;
            for(int k=0;k<i;k++)if(!blocked[k*t+j]&&a[k*t+j]<=n.Residual[k])h++;
            if(i<r)x[i*t+j]=1;at=n.Children[h];
        }
        if(nodes[at].Tag==2){var n=nodes[at];var picks=direct[at];for(int k=0;k<picks.Length;k++)if(picks[k]>=0)x[picks[k]*t+n.Task+k]=1;}
        if(MatrixAdmission.Value(m,x)!=lower[0])throw new Exception("dag witness");
        if(lower[0]<f.Lower){x=f.Incumbent.ToArray();lower[0]=f.Lower;}
        long u0=Math.Min(f.Bound.Upper,upper[0]);
        if(u0<lower[0])throw new Exception("dag interval");
        return new(f.Bound.Digest,f,x,lower[0],u0,nodes.ToArray());
    }
    // Independent proof replay: full state equality, every legal transition, strict depth, no unreachable nodes.
    internal static long Verify(IntegralMatrix m,GapDagProof p){
        Admit(m,p.Filter);var f=p.Filter;int r=f.Bound.Resources,t=f.Bound.Tasks;const long D=GapUpperVerifier.D;
        if(p.Digest!=MatrixAdmission.Digest(m)||p.Nodes.Length<1||p.Nodes.Length>Limit||MatrixAdmission.Value(m,p.Witness)!=p.Lower||p.Lower<f.Lower||f.Excluded.Any(k=>p.Witness[k]!=0))throw new Exception("dag binding");
        var maps=m.Rows.Take(r).Select(row=>row.Index.Select((k,j)=>(k,a:row.Coeff[j])).ToDictionary(x=>x.k,x=>x.a)).ToArray();
        var blocked=f.Excluded.ToHashSet();long Load(int i,int j)=>maps[i].GetValueOrDefault(i*t+j);
        var sum=new long[t+1,r];for(int j=t-1;j>=0;j--)for(int i=0;i<r;i++)sum[j,i]=sum[j+1,i]+(blocked.Contains(i*t+j)?0:Load(i,j));
        long[] Normalize(int j,long[] x)=>x.Select((v,i)=>Math.Min(v,sum[j,i])).ToArray();
        var root=p.Nodes[0];if(root.Task!=0||!root.Residual.SequenceEqual(Normalize(0,m.Rows.Take(r).Select(row=>row.U).ToArray())))throw new Exception("root");
        var unique=new HashSet<string>(StringComparer.Ordinal);var seen=new bool[p.Nodes.Length];var ub=new long[p.Nodes.Length];
        foreach(var n in p.Nodes){
            if(n.Task<0||n.Task>t||n.Residual.Length!=r||n.Residual.Where((v,i)=>v<0||v>sum[n.Task,i]).Any()||!unique.Add(n.Task+":"+string.Join(",",n.Residual)))throw new Exception("state");
        }
        foreach(int id in Enumerable.Range(0,p.Nodes.Length).OrderByDescending(i=>p.Nodes[i].Task)){
            var n=p.Nodes[id];int j=n.Task;
            if(n.Tag is 0 or 2){
                if(n.Children.Length!=0)throw new Exception("terminal children");
                Int128 priced=0,unpriced=0;var use=new long[r];for(int i=0;i<r;i++)priced+=(Int128)n.Residual[i]*f.Bound.Multipliers[i];
                for(int s=j;s<t;s++){
                    Int128 z=0;long v=0;int pick=-1;
                    for(int i=0;i<r;i++){
                        int k=i*t+s;long a=Load(i,s);if(blocked.Contains(k)||a>n.Residual[i])continue;
                        long c=m.Cost[k];if(c>v){v=c;pick=i;}
                        z=Int128.Max(z,(Int128)D*c-(Int128)f.Bound.Multipliers[i]*a);
                    }
                    if(pick>=0)use[pick]+=Load(pick,s);priced+=z;unpriced+=(Int128)D*v;
                }
                if(n.Tag==2&&use.Where((v,i)=>v>n.Residual[i]).Any())throw new Exception("false direct closure");
                ub[id]=checked((long)((n.Tag==2?unpriced:Int128.Min(priced,unpriced))/D));
            }else{
                if(n.Tag!=1||j==t)throw new Exception("tag");
                int h=0;for(int i=0;i<=r;i++){
                    if(i<r&&(blocked.Contains(i*t+j)||Load(i,j)>n.Residual[i]))continue;
                    if(h>=n.Children.Length)throw new Exception("missing child");int child=n.Children[h++];
                    if(child<0||child>=p.Nodes.Length)throw new Exception("child index");
                    var residual=n.Residual.ToArray();if(i<r)residual[i]-=Load(i,j);
                    if(p.Nodes[child].Task!=j+1||!p.Nodes[child].Residual.SequenceEqual(Normalize(j+1,residual)))throw new Exception("transition");
                    ub[id]=Math.Max(ub[id],(i==r?0:m.Cost[i*t+j])+ub[child]);
                }
                if(h!=n.Children.Length)throw new Exception("extra child");
            }
        }
        void Mark(int id){if(seen[id])return;seen[id]=true;foreach(int c in p.Nodes[id].Children)Mark(c);}
        Mark(0);if(seen.Any(v=>!v))throw new Exception("unreachable");
        long upper=Math.Min(f.Bound.Upper,ub[0]);if(p.Upper!=upper||p.Lower>upper)throw new Exception("bound");return upper;
    }
    internal static void Audit(){
        int cases=0,partialClosed=0,rejected=0,direct=0,shared=0;long masks=0;
        for(int h=0;h<96;h++){
            var m=GapCertifiedTree.Model(3900101+h,3,4);var b=GapBound.Produce(m,3,4);var x=GapPrimal.Construct(m,3,4,b,true);var f=GapCombined.Produce(m,GapCapacityBound.Produce(m,b),x);
            var p=Solve(m,f,Limit);Verify(m,p);var small=Solve(m,f,5);Verify(m,small);
            long exact=0;for(int mask=0;mask<1<<m.N;mask++){masks++;var bits=Enumerable.Range(0,m.N).Select(k=>(long)((mask>>k)&1)).ToArray();if(m.Rows.Any(row=>row.Index.Select((k,j)=>row.Coeff[j]*bits[k]).Sum()>row.U))continue;exact=Math.Max(exact,MatrixAdmission.Value(m,bits));}
            if(p.Lower!=exact||p.Upper!=exact||small.Lower>exact||small.Upper<exact)throw new Exception("oracle");
            if(small.Lower==small.Upper)partialClosed++;
            direct+=p.Nodes.Count(n=>n.Tag==2);shared+=p.Nodes.Sum(n=>n.Children.Length)-(p.Nodes.Length-1);
            void Reject(GapDagProof bad){bool ok=false;try{Verify(m,bad);}catch{ok=true;}if(!ok)throw new Exception("tamper");rejected++;}
            Reject(p with{Upper=p.Upper+1});Reject(p with{Digest="wrong"});var nodes=p.Nodes.ToArray();nodes[0]=nodes[0] with{Task=1};Reject(p with{Nodes=nodes});
            int split=Array.FindIndex(p.Nodes,n=>n.Tag==1);if(split>=0){nodes=p.Nodes.ToArray();nodes[split]=nodes[split] with{Children=nodes[split].Children.SkipLast(1).ToArray()};Reject(p with{Nodes=nodes});}
            cases++;Console.WriteLine(JsonSerializer.Serialize(new{kind="case",h,m,p,small,exact},CertifiedQuotient.Json));
        }
        Console.WriteLine(JsonSerializer.Serialize(new{kind="summary",cases,masks,partialClosed,rejected,direct,shared,valid=true}));
    }
    internal static void Study(){
        for(int h=0;h<24;h++){
            int t=h<12?12:20;var m=GapCertifiedTree.Model(3930101+h,3,t);var b=GapBound.Produce(m,3,t);var x=GapPrimal.Construct(m,3,t,b,true);var f=GapCombined.Produce(m,GapCapacityBound.Produce(m,b),x);
            var native=MatrixReference.Highs(m);long? reference=native.Value.HasValue?-native.Value.Value:null;
            foreach(int budget in new[]{128,1024})for(int a=0;a<2;a++){
                bool dag=(a+h)%2==1;long start=Stopwatch.GetTimestamp();long l,u;int count,bytes,shared=0,direct=0;object proof;
                if(dag){var p=Solve(m,f,budget);Verify(m,p);l=p.Lower;u=p.Upper;count=p.Nodes.Length;shared=p.Nodes.Sum(n=>n.Children.Length)-(count-1);direct=p.Nodes.Count(n=>n.Tag==2);proof=p;}
                else{var p=GapCertifiedTree.Solve(m,f,budget);GapCertifiedTree.Verify(m,p);l=p.Lower;u=p.Upper;count=p.Tree.Length;proof=p;}
                bytes=JsonSerializer.SerializeToUtf8Bytes(proof,CertifiedQuotient.Json).Length;double ms=(Stopwatch.GetTimestamp()-start)*1000d/Stopwatch.Frequency;
                if(reference.HasValue&&(reference>u||native.Status=="Optimal"&&reference<l))throw new Exception("reference");
                Console.WriteLine(JsonSerializer.Serialize(new{h,t,budget,arm=dag?"dag":"tree",l,u,formal=l==u,count,bytes,shared,direct,ms,reference,native=native.Status,m,proof},CertifiedQuotient.Json));
            }
        }
    }
}
