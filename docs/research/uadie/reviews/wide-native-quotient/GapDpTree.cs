internal record GapDpBranchProof(GapTreeProof Tree,int Closures);
internal static class GapDpTree
{
    internal const int MaxNodes=8192;
    private static void Admit(IntegralMatrix m,GapCombinedProof f){
        if(f.Bound.Resources<1||f.Bound.Resources>8||f.Bound.Tasks<1||f.Bound.Tasks>32||m.N>256)throw new ArgumentException("tree envelope");
        GapCombined.Verify(m,f);
    }
    internal static GapDpBranchProof Solve(IntegralMatrix m,GapCombinedProof f,int budget,Func<bool>? stop=null,long workLimit=2_000_000){
        Admit(m,f);if(budget<1||budget>MaxNodes||workLimit<0||workLimit>2_000_000)throw new ArgumentException("node budget");
        int r=f.Bound.Resources,t=f.Bound.Tasks;const long D=GapUpperVerifier.D;
        var loads=new long[m.N];for(int i=0;i<r;i++)for(int k=0;k<m.Rows[i].Index.Length;k++)loads[m.Rows[i].Index[k]]=m.Rows[i].Coeff[k];
        var forbidden=new bool[m.N];foreach(int k in f.Excluded)forbidden[k]=true;
        var residual=m.Rows.Take(r).Select(row=>row.U).ToArray();var l=f.Bound.Multipliers;
        var witness=f.Incumbent.ToArray();var x=new long[m.N];long best=f.Lower,frontier=0;var tree=new List<byte>();long spent=0;int closures=0;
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
            if(j<t&&upper>best&&stop?.Invoke()!=true&&spent<workLimit){
                var sub=Suffix(m,r,t,j,residual,loads,forbidden);
                var estimate=GapCapacityDp.Estimate(sub,r,t-j,Math.Min(100_000,workLimit-spent));
                if(estimate!=null){
                    spent+=estimate.Transitions;
                    var proof=GapCapacityDp.Solve(sub,r,t-j,stop,estimate.Transitions);
                    if(proof!=null){
                        long exact=value+proof.Value;
                        if(exact>best){best=exact;witness=x.ToArray();for(int i=0;i<r;i++)for(int q=j;q<t;q++)witness[i*t+q]=proof.Witness[i*(t-j)+q-j];}
                        tree.Add(2);closures++;frontier=Math.Max(frontier,exact);return;
                    }
                }
            }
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
        return new(new(f.Bound.Digest,f,witness,best,Math.Max(best,frontier),tree.ToArray()),closures);
    }
    // Independent recursive partition replay. Never trusts producer bounds or branch counts.
    internal static long Verify(IntegralMatrix m,GapDpBranchProof result,Func<bool>? stop=null){
        var p=result.Tree;Admit(m,p.Filter);
        if(p.Digest!=MatrixAdmission.Digest(m)||p.Tree.Length<1||p.Tree.Length>MaxNodes||MatrixAdmission.Value(m,p.Witness)!=p.Lower||p.Lower<p.Filter.Lower)throw new Exception("tree binding");
        int r=p.Filter.Bound.Resources,t=p.Filter.Bound.Tasks;const long D=GapUpperVerifier.D;
        var loads=m.Rows.Take(r).Select(row=>row.Index.Select((k,j)=>(k,a:row.Coeff[j])).ToDictionary(x=>x.k,x=>x.a)).ToArray();
        var excluded=p.Filter.Excluded.ToHashSet();
        var remain=m.Rows.Take(r).Select(row=>row.U).ToArray();
        long max=p.Lower;int cursor=0,closures=0;long spent=0;
        void Read(int task,long value){
            if(stop?.Invoke()==true)throw new OperationCanceledException();
            if(cursor>=p.Tree.Length)throw new Exception("truncated tree");
            byte tag=p.Tree[cursor++];
            if(tag==2){
                if(task==t)throw new Exception("DP terminal depth");
                int n=t-task;var costs=new long[r*n];var rows=new List<WeightedRow>();
                for(int i=0;i<r;i++){
                    var ix=new List<int>();var coeff=new List<long>();
                    for(int j=0;j<n;j++){
                        int old=i*t+task+j,k=i*n+j;long load=loads[i].GetValueOrDefault(old);
                        costs[k]=excluded.Contains(old)?0:m.Cost[old];
                        if(load>0){ix.Add(k);coeff.Add(load);}
                    }
                    rows.Add(new(ix.ToArray(),coeff.ToArray(),0,remain[i]));
                }
                for(int j=0;j<n;j++)rows.Add(new(Enumerable.Range(0,r).Select(i=>i*n+j).ToArray(),Enumerable.Repeat(1L,r).ToArray(),0,1));
                var sub=new IntegralMatrix(r*n,new long[r*n],Enumerable.Repeat(1L,r*n).ToArray(),costs,0,"max",rows.ToArray());
                var estimate=GapCapacityDp.Estimate(sub,r,n,Math.Min(100_000,2_000_000-spent))??throw new Exception("DP terminal budget");
                spent+=estimate.Transitions;var exact=GapCapacityDp.Oracle(sub,r,n,stop,work:estimate.Transitions)??throw new OperationCanceledException("DP terminal not completed");
                max=Math.Max(max,value+exact);closures++;return;
            }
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
        if(closures!=result.Closures||cursor!=p.Tree.Length||max!=p.Upper||p.Upper>p.Filter.Bound.Upper||p.Filter.Excluded.Any(k=>p.Witness[k]!=0))throw new Exception("tree coverage/bound");
        return max;
    }
    private static IntegralMatrix Suffix(IntegralMatrix m,int r,int t,int j,long[] residual,long[] loads,bool[] blocked){
        int n=t-j;var costs=new long[r*n];var rows=new List<WeightedRow>();
        for(int i=0;i<r;i++){
            var idx=new List<int>();var weights=new List<long>();
            for(int k=j;k<t;k++){
                int old=i*t+k,col=i*n+k-j;long a=blocked[old]?residual[i]+1:loads[old];costs[col]=m.Cost[old];
                if(a>0){idx.Add(col);weights.Add(a);}
            }
            rows.Add(new(idx.ToArray(),weights.ToArray(),0,residual[i]));
        }
        for(int k=0;k<n;k++)rows.Add(new(Enumerable.Range(0,r).Select(i=>i*n+k).ToArray(),Enumerable.Repeat(1L,r).ToArray(),0,1));
        return new(r*n,new long[r*n],Enumerable.Repeat(1L,r*n).ToArray(),costs,0,"max",rows.ToArray());
    }
}
