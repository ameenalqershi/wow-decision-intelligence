internal static class LaminarDirect
{
    // A subtree carries fixed selections and a sorted sequence of optional marginal costs.
    private sealed record Profile(List<int> Fixed,List<int> Optional);
    internal static LaminarEvidence? Solve(IntegralMatrix input)
    {
        var m=MatrixAdmission.Snapshot(input);MatrixAdmission.Check(m);string d=MatrixAdmission.Digest(m);
        var map=LaminarReduction.Discover(m);if(map==null)return null;
        var (parent,owner)=map.Value;int r=m.Rows.Length;
        var network=LaminarReduction.Network(m,parent,owner);
        try{GeneralFlow.Admit(network);}catch(Exception e)when(e is ArgumentException or OverflowException){return null;}
        var children=Enumerable.Range(0,r+1).Select(_=>new List<int>()).ToArray();
        var own=Enumerable.Range(0,r+1).Select(_=>new List<int>()).ToArray();
        for(int j=0;j<r;j++)children[parent[j]].Add(j);
        for(int i=0;i<m.N;i++)own[owner[i]].Add(i);
        var cost=MatrixAdmission.MinCost(m);
        var profiles=new Profile?[r+1];
        foreach(int j in Enumerable.Range(0,r).OrderBy(i=>m.Rows[i].Index.Length).Append(r)){
            var fixedBits=new List<int>();var optional=new List<int>(own[j]);
            foreach(int child in children[j]){
                var q=profiles[child];if(q==null)return LaminarReduction.Solve(m);
                fixedBits.AddRange(q.Fixed);optional.AddRange(q.Optional);
            }
            int l=j==r?0:checked((int)m.Rows[j].L),u=j==r?m.N:checked((int)m.Rows[j].U);
            int min=Math.Max(l,fixedBits.Count),max=Math.Min(u,fixedBits.Count+optional.Count);
            if(min>max)return LaminarReduction.Solve(m);
            optional.Sort((a,b)=>{int c=cost[a].CompareTo(cost[b]);return c!=0?c:a.CompareTo(b);});
            int take=min-fixedBits.Count;
            fixedBits.AddRange(optional.Take(take));
            profiles[j]=new(fixedBits,optional.Skip(take).Take(max-min).ToList());
        }
        var root=profiles[r]!;var x=new long[m.N];
        foreach(int i in root.Fixed)x[i]=1;
        foreach(int i in root.Optional)if(cost[i]<0)x[i]=1;
        long value=MatrixAdmission.Value(m,x);
        var flow=new long[network.Arcs.Length];Array.Copy(x,flow,m.N);
        for(int j=0;j<r;j++)flow[m.N+j]=m.Rows[j].Index.Sum(i=>x[i]);
        flow[^1]=x.Sum();
        // Recover the same independent residual potential certificate as the native path.
        var dist=new Int128[network.N];
        for(int pass=0;pass<network.N;pass++){
            bool changed=false;
            void Relax(int a,int b,long c){var v=dist[a]+c;if(v<dist[b]){dist[b]=v;changed=true;}}
            for(int i=0;i<flow.Length;i++){
                var a=network.Arcs[i];if(flow[i]<a.Upper)Relax(a.From,a.To,a.Cost);
                if(flow[i]>a.Lower)Relax(a.To,a.From,-a.Cost);
            }
            if(!changed)break;if(pass==network.N-1)throw new Exception("direct negative residual cycle");
        }
        long normalized=m.Sense=="min"?value-m.Offset:m.Offset-value;
        var f=new NetworkDecision("Optimal",normalized,flow,dist.Select(v=>checked((long)v)).ToArray(),null);
        return new(m,d,"Optimal",value,x,new(d,parent,owner,f));
    }
}
