using IndustrialGeneralMath;
using AdvancedResearch.Span;
namespace AdvancedResearch.Blocks;
internal static class BlockProducer
{
    // Greedy degree-ordered hyperedge unions with a hard column-count cap.
    // Small rows preferentially become local. Large or sparse cross-block rows remain explicit.
    internal static BlockPlan? Discover(LinearModel m,int maxBlockColumns,CancellationToken ct)
    {
        if(maxBlockColumns is <1 or >100_000||!SpanProof.Admitted(m,ct))return null;
        int n=m.Variables.Length;var parents=Enumerable.Range(0,n).ToArray();var sizes=Enumerable.Repeat(1,n).ToArray();
        int Root(int x){while(x!=parents[x]){parents[x]=parents[parents[x]];x=parents[x];}return x;}
        void Union(int a,int b){a=Root(a);b=Root(b);if(a==b)return;if(sizes[a]<sizes[b])(a,b)=(b,a);parents[b]=a;sizes[a]+=sizes[b];}
        // Bucket ordering by support size (stable original row order in a bucket).
        var buckets=new SortedDictionary<int,List<int>>();
        for(int i=0;i<m.Rows.Length;i++)
        {
            ct.ThrowIfCancellationRequested();
            int size=m.Rows[i].Terms.Length;
            if(size==0||size>maxBlockColumns)continue;
            if(!buckets.TryGetValue(size,out var bucket))buckets.Add(size,bucket=[]);
            bucket.Add(i);
        }
        foreach(var bucket in buckets.Values)foreach(int i in bucket)
        {
            ct.ThrowIfCancellationRequested();
            var roots=new HashSet<int>();int total=0;
            foreach(var (j,_) in m.Rows[i].Terms)
            {
                ct.ThrowIfCancellationRequested();
                int root=Root(j);if(roots.Add(root))total+=sizes[root];
                if(total>maxBlockColumns)break;
            }
            if(total>maxBlockColumns)continue;
            int a=roots.First();foreach(int b in roots){ct.ThrowIfCancellationRequested();Union(a,b);}
        }
        var ids=new Dictionary<int,int>();var owner=new int[n];
        for(int j=0;j<n;j++)
        {
            ct.ThrowIfCancellationRequested();int r=Root(j);
            if(!ids.TryGetValue(r,out int id))ids.Add(r,id=ids.Count);owner[j]=id;
        }
        var rowOwner=new int[m.Rows.Length];
        for(int i=0;i<m.Rows.Length;i++)
        {
            ct.ThrowIfCancellationRequested();
            var terms=m.Rows[i].Terms;int b=terms.Length==0?-1:owner[terms[0].Column];
            foreach(var (j,_) in terms){ct.ThrowIfCancellationRequested();if(owner[j]!=b){b=-1;break;}}
            rowOwner[i]=b;
        }
        var p=new BlockPlan(owner,rowOwner,ids.Count);
        return BlockProof.Verify(m,p,ct) is null?null:p;
    }
}
