using System.Diagnostics;
using System.Numerics;
using System.Text.Json;
using Highs;
using IndustrialGeneralMath;
using WowDi.Research.Sparse;

internal record ComponentReceipt(string Digest,int[] Columns,int[] Rows,string Route,string[]? X,string[]? Y,MatrixEvidence? Old,[property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] FiniteProof? Finite=null,[property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] BranchProof? Tree=null);
internal record ConvergenceReceipt(string Digest,string Status,string? Objective,string? Bound,ComponentReceipt[] Components,int Reused,[property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] LinkingReceipt? Linking=null);
internal sealed class IndustrialUnified(bool treeEnabled=false,bool pivotEnabled=false,bool linkingEnabled=false)
{
    private readonly Dictionary<string,ComponentReceipt> memory=new(StringComparer.Ordinal);
    private readonly MatrixDispatcher old=new(true,true,true,true,true,true);
    private sealed record Block(int[] Columns,int[] Rows,LinearModel Model);
    private static Block[] Split(LinearModel m)
    {
        int n=m.Variables.Length;var parents=Enumerable.Range(0,n).ToArray();
        int Root(int x){while(parents[x]!=x){parents[x]=parents[parents[x]];x=parents[x];}return x;}
        foreach(var row in m.Rows)
        {
            if(row.Terms.Length==0){if(row.Lower is {} l&&l.Sign>0||row.Upper is {} u&&u.Sign<0)throw new NotSupportedException("inconsistent constant row");continue;}
            int a=row.Terms[0].Column;
            foreach(var (j,_) in row.Terms)parents[Root(j)]=Root(a);
        }
        var rowGroups=m.Rows.Select((r,i)=>(r,i)).Where(x=>x.r.Terms.Length>0).ToLookup(x=>Root(x.r.Terms[0].Column),x=>x.i);
        return Enumerable.Range(0,n).GroupBy(Root).Select(g=>{
            var cols=g.ToArray();var rs=rowGroups[g.Key].ToArray();var map=cols.Select((j,k)=>(j,k)).ToDictionary(x=>x.j,x=>x.k);
            var sub=new LinearModel(m.Maximize,Q.Zero,cols.Select(j=>m.Variables[j]).ToArray(),rs.Select(i=>m.Rows[i] with{Terms=m.Rows[i].Terms.Select(t=>(map[t.Column],t.Value)).ToArray()}).ToArray());
            return new Block(cols,rs,sub);
        }).ToArray();
    }
    private static IntegralMatrix? Project(LinearModel m)
    {
        bool Fits(Q q)=>q.IsInteger&&q.N>=long.MinValue&&q.N<=long.MaxValue;
        long L(Q q)=>checked((long)q.N);
        if(m.Variables.Length==0||m.Variables.Any(v=>!v.Integer||v.Lower is null||v.Upper is null||!Fits(v.Lower.Value)||!Fits(v.Upper.Value)||!Fits(v.Cost)))return null;
        var lo=m.Variables.Select(v=>L(v.Lower!.Value)).ToArray();var hi=m.Variables.Select(v=>L(v.Upper!.Value)).ToArray();
        var rows=new List<WeightedRow>();
        foreach(var r in m.Rows)
        {
            if(r.Terms.Any(t=>!Fits(t.Value))||r.Lower is {} rl&&!Fits(rl)||r.Upper is {} ru&&!Fits(ru))return null;
            BigInteger min=0,max=0;
            foreach(var (j,q) in r.Terms){min+=q.N*(q.Sign>0?lo[j]:hi[j]);max+=q.N*(q.Sign>0?hi[j]:lo[j]);}
            var lower=r.Lower?.N??min;var upper=r.Upper?.N??max;
            if(lower<long.MinValue||lower>long.MaxValue||upper<long.MinValue||upper>long.MaxValue)return null;
            rows.Add(new(r.Terms.Select(t=>t.Column).ToArray(),r.Terms.Select(t=>L(t.Value)).ToArray(),(long)lower,(long)upper));
        }
        var matrix=new IntegralMatrix(lo.Length,lo,hi,m.Variables.Select(v=>L(v.Cost)).ToArray(),0,m.Maximize?"max":"min",rows.ToArray());
        try{MatrixAdmission.Check(matrix);return matrix;}catch(ArgumentException){return null;}catch(OverflowException){return null;}
    }
    private (Q[] X,Q[] Y) GeneralProposal(LinearModel m)
    {
        if(m.Variables.Any(v=>v.Integer))return MipRecovery.Propose(m);
        // LP relaxation; only exact feasible integer witnesses can be accepted for a mixed block.
        var start=new int[m.Rows.Length];var col=new List<int>();var val=new List<double>();
        for(int i=0;i<m.Rows.Length;i++){start[i]=col.Count;foreach(var (j,a) in m.Rows[i].Terms){col.Add(j);val.Add(a.ToDouble());}}
        var hmodel=new HighsModel(m.Variables.Select(v=>v.Cost.ToDouble()).ToArray(),
            m.Variables.Select(v=>v.Lower?.ToDouble()??-1e30).ToArray(),m.Variables.Select(v=>v.Upper?.ToDouble()??1e30).ToArray(),
            m.Rows.Select(r=>r.Lower?.ToDouble()??-1e30).ToArray(),m.Rows.Select(r=>r.Upper?.ToDouble()??1e30).ToArray(),
            start,col.ToArray(),val.ToArray(),null,0,HighsMatrixFormat.kRowwise,m.Maximize?HighsObjectiveSense.kMaximize:HighsObjectiveSense.kMinimize);
        using var h=new HighsLpSolver();h.setBoolOptionValue("output_flag",0);h.setIntOptionValue("threads",1);h.setIntOptionValue("random_seed",1);h.setDoubleOptionValue("time_limit",2);
        if(h.passLp(hmodel)==HighsStatus.kError)throw new InvalidOperationException("native admission");
        h.run();if(h.GetModelStatus()!=HighsModelStatus.kOptimal)throw new NotSupportedException("no basis proposal");
        var basis=h.getBasis();var original=BasisRecovery.Recover(m,basis);
        if(pivotEnabled&&ExactLinear.Check(m,original.X,original.Y).Status is Verdict.VerifiedFeasible or Verdict.CertifiedGap)
        {
            try{var improved=ExactPivot.Solve(m,basis);return(improved.X,improved.Y);}
            catch(Exception e)when(e is ArgumentException or OverflowException or InvalidOperationException or NotSupportedException){}
        }
        return original;
    }
    private static (Q[] X,Q? Bound) CheckBlock(Block block,ComponentReceipt e)
    {
        var m=block.Model;
        if(e.Digest!=StrictMps.SemanticHash(m)||!e.Columns.SequenceEqual(block.Columns)||!e.Rows.SequenceEqual(block.Rows))throw new InvalidOperationException("block mapping");
        Q[] x=e.X?.Select(s=>ExactToken.Parse(s,true)).ToArray()??throw new InvalidOperationException("missing witness");
        var feasibility=ExactLinear.Check(m,x,null);
        if(feasibility.Status!=Verdict.VerifiedFeasible)throw new InvalidOperationException("original block witness");
        if(e.Route=="ExactTree"){if(e.Tree is null||e.Old is not null||e.Y is not null||e.Finite is not null)throw new InvalidOperationException("tree schema");return(x,BranchVerifier.Check(m,x,e.Tree));}
        if(e.Tree is not null)throw new InvalidOperationException("unexpected tree proof");
        if(e.Route=="ExactMIP"){if(e.Old is not null||e.Y is not null||e.Finite is null)throw new InvalidOperationException("finite proof schema");return(x,FiniteMipProof.Verify(m,x,e.Finite));}
        if(e.Finite is not null)throw new InvalidOperationException("unexpected finite proof");
        if(e.Route=="UADIE")
        {
            var p=Project(m)??throw new InvalidOperationException("invalid projection");var old=e.Old??throw new InvalidOperationException("missing old proof");
            if(old.Digest!=MatrixAdmission.Digest(p)||old.Digest!=MatrixAdmission.Digest(old.Source)||old.X is null||
                !x.SequenceEqual(old.X.Select(v=>Q.Of(v)))||old.Value is null||feasibility.Objective!=Q.Of(old.Value.Value)||e.Y is not null)throw new InvalidOperationException("old proof binding");
            MatrixVerifier.Replay(old);
            return (x,old.Assurance=="ProvenOptimal"?feasibility.Objective:null);
        }
        if(e.Route!="ExactLP"||e.Old is not null||e.Y is null)throw new InvalidOperationException("route");
        var receipt=ExactLinear.Check(m,x,e.Y.Select(s=>ExactToken.Parse(s,true)).ToArray());
        if(receipt.Status==Verdict.Rejected)throw new InvalidOperationException("invalid rational proof");
        return (x,receipt.Bound);
    }
    internal ConvergenceReceipt Decide(LinearModel source,bool oldOnly=false)
    {
        if(linkingEnabled&&!oldOnly)
        {
            try
            {
                var rows=LinkingProducer.Discover(source);
                // Bounded multiplier search; exact multiplier side and all sub-bounds independently verified.
                var link=LinkingProducer.Search(source,rows.Single());
                var (objective,bound)=LinkingVerifier.Check(source,link);
                if(objective==bound)return new(StrictMps.SemanticHash(source),"ProvenOptimal",objective.ToString(),bound.ToString(),[],0,link);
            }
            catch(Exception ex)when(ex is ArgumentException or OverflowException or InvalidOperationException or NotSupportedException){}
        }
        var blocks=Split(source);var evidence=new List<ComponentReceipt>();int reused=0;
        foreach(var block in blocks)
        {
            var m=block.Model;string digest=StrictMps.SemanticHash(m);
            if(!oldOnly&&memory.TryGetValue(digest,out var hit))
            {
                var rebound=hit with{Columns=block.Columns,Rows=block.Rows};
                CheckBlock(block,rebound);evidence.Add(rebound);reused++;continue;
            }
            ComponentReceipt? e=null;
            if(Project(m) is {} p)
            {
                var r=old.Decide(p,new PhaseTrace(),true);
                if(r.X is not null)e=new(digest,block.Columns,block.Rows,"UADIE",r.X.Select(v=>v.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray(),null,r);
                if((e is null||r.Assurance!="ProvenOptimal")&&!oldOnly)
                {
                    // Keep existing feasible solution if the new route cannot produce a stronger witness.
                    try{var (x,y)=GeneralProposal(m);var rec=ExactLinear.Check(m,x,y);if(rec.Status==Verdict.ProvenOptimal||e is null&&rec.Status!=Verdict.Rejected)e=new(digest,block.Columns,block.Rows,"ExactLP",x.Select(q=>q.ToString()).ToArray(),y.Select(q=>q.ToString()).ToArray(),null);}catch(Exception ex)when(ex is ArgumentException or OverflowException or InvalidOperationException or NotSupportedException){}
                }
            }
            else if(!oldOnly)
            {
                try{var (x,y)=GeneralProposal(m);var rec=ExactLinear.Check(m,x,y);if(rec.Status!=Verdict.Rejected)e=new(digest,block.Columns,block.Rows,"ExactLP",x.Select(q=>q.ToString()).ToArray(),y.Select(q=>q.ToString()).ToArray(),null);}catch(Exception ex)when(ex is ArgumentException or OverflowException or InvalidOperationException or NotSupportedException){}
            }
            if(!oldOnly&&m.Variables.Any(v=>v.Integer)&&(e is null||CheckBlock(block,e).Bound!=ExactLinear.Check(m,CheckBlock(block,e).X,null).Objective))
            {
                try{var (x,proof)=FiniteMipProof.Produce(m);e=new(digest,block.Columns,block.Rows,"ExactMIP",x.Select(q=>q.ToString()).ToArray(),null,null,proof);}
                catch(Exception ex)when(ex is ArgumentException or OverflowException or InvalidOperationException or NotSupportedException){}
            }
            if(treeEnabled&&!oldOnly&&e is not null&&m.Variables.Any(v=>v.Integer))
            {
                var checkedCandidate=CheckBlock(block,e);
                if(checkedCandidate.Bound!=ExactLinear.Check(m,checkedCandidate.X,null).Objective)
                {
                    try
                    {
                        var tree=m.Variables.Length<=32&&m.Rows.Length<=32?BranchProducer.Produce(m,checkedCandidate.X,4095,12):BranchProducer.Produce(m,checkedCandidate.X);
                        BranchVerifier.Check(m,checkedCandidate.X,tree);
                        e=new(digest,block.Columns,block.Rows,"ExactTree",e.X,null,null,Tree:tree);
                    }
                    catch(Exception ex)when(ex is ArgumentException or OverflowException or InvalidOperationException or NotSupportedException){}
                }
            }
            if(e is null)return new(StrictMps.SemanticHash(source),"Unsupported",null,null,[],0);
            var verified=CheckBlock(block,e);
            if(verified.Bound is {} b&&ExactLinear.Check(m,verified.X,null).Objective==b)memory[digest]=e;
            evidence.Add(e);
        }
        return Assemble(source,blocks,evidence.ToArray(),reused);
    }
    private static ConvergenceReceipt Assemble(LinearModel m,Block[] blocks,ComponentReceipt[] proofs,int reused)
    {
        if(blocks.Length!=proofs.Length)throw new InvalidOperationException("block coverage");
        var x=new Q[m.Variables.Length];Q? bound=m.Offset;
        for(int k=0;k<blocks.Length;k++)
        {
            var (v,b)=CheckBlock(blocks[k],proofs[k]);
            for(int j=0;j<v.Length;j++)x[blocks[k].Columns[j]]=v[j];
            bound=bound is {} old&&b is {} next?old+next:null;
        }
        var r=ExactLinear.Check(m,x,null);if(r.Status!=Verdict.VerifiedFeasible)throw new InvalidOperationException("original model witness");
        if(bound is {} bb&&(m.Maximize?bb<r.Objective:bb>r.Objective))throw new InvalidOperationException("global bound contradiction");
        return new(StrictMps.SemanticHash(m),bound is null?"VerifiedFeasible":bound==r.Objective?"ProvenOptimal":"CertifiedGap",r.Objective?.ToString(),bound?.ToString(),proofs,reused);
    }
    internal static void Replay(LinearModel m,ConvergenceReceipt e)
    {
        if(e.Digest!=StrictMps.SemanticHash(m))throw new InvalidOperationException("source digest");
        if(e.Linking is {} link)
        {
            if(e.Components.Length!=0||e.Reused!=0)throw new InvalidOperationException("link envelope");
            var (z,b)=LinkingVerifier.Check(m,link);
            if(e.Objective!=z.ToString()||e.Bound!=b.ToString()||e.Status!=(z==b?"ProvenOptimal":"CertifiedGap"))throw new InvalidOperationException("link receipt");
            return;
        }
        var r=Assemble(m,Split(m),e.Components,e.Reused);
        if(r.Status!=e.Status||r.Objective!=e.Objective||r.Bound!=e.Bound)throw new InvalidOperationException("receipt mismatch");
    }
    internal static void Command(string[] args){if(args.Length>0&&args[0].StartsWith("factory",StringComparison.Ordinal))FactoryTests.Run(args);else if(args.Length>0&&args[0].StartsWith("incremental",StringComparison.Ordinal))IncrementalTests.Run(args);else if(args.Length>0&&args[0].StartsWith("link",StringComparison.Ordinal))LinkingTests.Run(args);else if(args.Length>0&&args[0].StartsWith("pivot",StringComparison.Ordinal))PivotTests.Run(args);else if(args.Length>0&&args[0].StartsWith("tree",StringComparison.Ordinal))TreeTests.Run(args);else if(args.Length>0&&args[0].StartsWith("leaf",StringComparison.Ordinal))InfeasibleLeafTests.Run(args);else if(args.Length>0&&args[0].StartsWith("profile",StringComparison.Ordinal))ProfileTests.Run(args);else if(args.Length>0&&args[0].StartsWith("mip",StringComparison.Ordinal))MipTests.Run(args);else if(args.Length>0&&args[0].StartsWith("clst",StringComparison.Ordinal))IndustrialClst.Run(args);else UnifiedTests.Run(args);}
}
