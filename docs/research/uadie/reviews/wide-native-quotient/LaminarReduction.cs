internal record LaminarProof(string Digest,int[] Parent,int[] Owner,NetworkDecision Decision);
internal record LaminarEvidence(IntegralMatrix Source,string Digest,string Status,long? Value,long[]? X,LaminarProof? Proof);
internal static class LaminarReduction
{
    // Strict grammar: unique nonempty unit scopes, bounded binary domains, laminar inclusion forest.
    internal static (int[] Parent,int[] Owner)? Discover(IntegralMatrix m)
    {
        if(m.Rows.Length<2||m.Rows.Length>1022||m.N>100000||m.Lower.Any(v=>v!=0)||m.Upper.Any(v=>v!=1)||m.Rows.Any(r=>r.Index.Length==0||r.L<0||r.U>r.Index.Length||r.Coeff.Any(a=>a!=1)))return null;
        if((long)(m.Rows.Length+2)*(m.N+m.Rows.Length+1)>8000000)return null;
        var order=Enumerable.Range(0,m.Rows.Length).OrderByDescending(j=>m.Rows[j].Index.Length).ToArray();
        int root=m.Rows.Length;var owner=Enumerable.Repeat(root,m.N).ToArray();var parent=new int[root];
        foreach(int j in order){
            var row=m.Rows[j];int p=owner[row.Index[0]];
            if(row.Index.Any(i=>owner[i]!=p)||p!=root&&m.Rows[p].Index.Length<=row.Index.Length)return null;
            parent[j]=p;foreach(int i in row.Index)owner[i]=j;
        }
        return(parent,owner);
    }
    internal static GeneralNetwork Network(IntegralMatrix m,int[] parent,int[] owner)
    {
        int root=m.Rows.Length,s=root+1;var arcs=new List<GeneralArc>(m.N+root+1);
        for(int i=0;i<m.N;i++)arcs.Add(new(s,owner[i],0,1,m.Sense=="min"?m.Cost[i]:-m.Cost[i]));
        for(int j=0;j<root;j++)arcs.Add(new(j,parent[j],m.Rows[j].L,m.Rows[j].U,0));
        arcs.Add(new(root,s,0,m.N,0));
        return new(root+2,new long[root+2],arcs.ToArray());
    }
    internal static LaminarEvidence? Solve(IntegralMatrix input)
    {
        var m=MatrixAdmission.Snapshot(input);MatrixAdmission.Check(m);string d=MatrixAdmission.Digest(m);
        return SolveOwned(m,d);
    }
    internal static LaminarEvidence? SolveOwned(IntegralMatrix m,string d)
    {
        var map=Discover(m);if(map==null)return null;
        var (p,o)=map.Value;var n=Network(m,p,o);
        try{GeneralFlow.Admit(n);}catch(Exception e)when(e is ArgumentException or OverflowException){return null;}
        var f=GeneralFlow.Solve(n,true);if(f.Status=="Unknown")return null;
        long[]? x=f.Flow?.Take(m.N).ToArray();long? value=f.Value.HasValue?checked(m.Offset+(m.Sense=="min"?f.Value.Value:-f.Value.Value)):null;
        return new(m,d,f.Status,value,x,new(d,p,o,f));
    }
}
internal static class LaminarVerifier
{
    // Independent coverage: for each variable walk its parent chain and reconstruct every source row.
    internal static GeneralNetwork VerifyMap(IntegralMatrix m,int[] p,int[] o)
    {
        int r=m.Rows.Length,s=r+1;
        if(p.Length!=r||o.Length!=m.N||m.Lower.Any(v=>v!=0)||m.Upper.Any(v=>v!=1)||r<2||r>1022||(long)(r+2)*(m.N+r+1)>8000000)throw new Exception("grammar");
        for(int j=0;j<r;j++){
            if(p[j]<0||p[j]>r||p[j]==j||m.Rows[j].Index.Length==0||m.Rows[j].L<0||m.Rows[j].U>m.Rows[j].Index.Length||m.Rows[j].Coeff.Any(a=>a!=1))throw new Exception("row");
            if(p[j]!=r&&m.Rows[p[j]].Index.Length<=m.Rows[j].Index.Length)throw new Exception("parent size");
        }
        var reconstructed=Enumerable.Range(0,r).Select(_=>new List<int>()).ToArray();long visits=0;
        for(int i=0;i<m.N;i++){
            int j=o[i];if(j<0||j>r)throw new Exception("owner");
            while(j!=r){if(++visits>2000000)throw new Exception("coverage budget");reconstructed[j].Add(i);j=p[j];}
        }
        for(int j=0;j<r;j++)if(!reconstructed[j].SequenceEqual(m.Rows[j].Index.Order()))throw new Exception("source row coverage");
        // Construct network independently from producer.
        var arcs=new GeneralArc[m.N+r+1];
        for(int i=0;i<m.N;i++)arcs[i]=new(s,o[i],m.Lower[i],m.Upper[i],m.Sense=="min"?m.Cost[i]:-m.Cost[i]);
        for(int j=0;j<r;j++)arcs[m.N+j]=new(j,p[j],m.Rows[j].L,m.Rows[j].U,0);
        arcs[^1]=new(r,s,0,m.N,0);
        var n=new GeneralNetwork(r+2,new long[r+2],arcs);GeneralFlow.Admit(n);return n;
    }
    internal static void Replay(LaminarEvidence e)
    {
        var m=e.Source;MatrixAdmission.Check(m);var p=e.Proof??throw new Exception("proof");
        if(MatrixAdmission.Digest(m)!=e.Digest||p.Digest!=e.Digest)throw new Exception("identity");
        var n=VerifyMap(m,p.Parent,p.Owner);var f=p.Decision;
        if(!NetworkVerifier.Verify(n,f,true)||f.Status!=e.Status)throw new Exception("network proof");
        if(f.Status=="Infeasible"){if(e.X!=null||e.Value!=null)throw new Exception("infeasible witness");return;}
        if(e.X==null||f.Flow==null||!f.Flow.AsSpan(0,m.N).SequenceEqual(e.X)||MatrixAdmission.Value(m,e.X)!=e.Value||e.Value!=m.Offset+(m.Sense=="min"?f.Value:-f.Value))throw new Exception("source witness");
    }
}
