using System.Text.Json;
using IndustrialGeneralMath;
using WowDi.Research.Sparse;
internal sealed record RevisionResult(ConvergenceReceipt Receipt,int Reused,int Solved,bool Fallback);
internal static class IncrementalLinking
{
    internal static ConvergenceReceipt Wrap(LinearModel m,LinkingReceipt p)
    {
        var (z,b)=LinkingVerifier.Check(m,p);
        return new(StrictMps.SemanticHash(m),z==b?"ProvenOptimal":"CertifiedGap",z.ToString(),b.ToString(),[],0,p);
    }
    // Prior evidence must be independently valid for the prior source. Local digests include complete modified objective.
    internal static RevisionResult Revise(LinearModel prior,ConvergenceReceipt previous,LinearModel next,bool fallback=true)
    {
        IndustrialUnified.Replay(prior,previous);
        if(previous.Status!="ProvenOptimal"||previous.Linking is not {} p)throw new NotSupportedException("prior linking optimum required");
        var cache=new Dictionary<string,ConvergenceReceipt>(StringComparer.Ordinal);
        foreach(var block in p.Blocks)
        {
            if(block.Proof.Status=="ProvenOptimal")cache.TryAdd(block.Proof.Digest,block.Proof);
        }
        var solver=new IndustrialUnified(treeEnabled:true,pivotEnabled:true);
        int reuse=0,solved=0;
        try
        {
            // Index identities explicitly retained. If row identity changes, do not assume old multipliers still refer to same row.
            if(p.LinkingRows.Any(i=>i<0||i>=next.Rows.Length||prior.Rows[i].Name!=next.Rows[i].Name))throw new NotSupportedException("linking identity changed");
            var q=p.Multipliers.Select(t=>ExactToken.Parse(t,true)).ToArray();
            var candidate=LinkingProducer.Build(next,p.LinkingRows,q,null,solver,sub=>{
                string key=StrictMps.SemanticHash(sub);
                if(cache.TryGetValue(key,out var old))
                {
                    IndustrialUnified.Replay(sub,old);reuse++;return old;
                }
                solved++;
                return solver.Decide(sub);
            });
            var r=Wrap(next,candidate);
            if(r.Status=="ProvenOptimal"){IndustrialUnified.Replay(next,r);return new(r,reuse,solved,false);}
        }
        catch(Exception e)when(e is ArgumentException or OverflowException or InvalidOperationException or NotSupportedException or FormatException){}
        if(!fallback)throw new NotSupportedException("revision requires full optimization");
        var fresh=new IndustrialUnified(treeEnabled:true,pivotEnabled:true,linkingEnabled:true).Decide(next);
        if(fresh.Status!="Unsupported")IndustrialUnified.Replay(next,fresh);
        return new(fresh,reuse,solved,true);
    }
}
