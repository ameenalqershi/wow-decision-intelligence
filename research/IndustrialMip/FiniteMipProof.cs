using System.Numerics;
using IndustrialGeneralMath;
using WowDi.Research.Sparse;

internal record FixedLeaf(string[] X,string[] Y,[property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool Infeasible=false);
internal record FiniteProof(FixedLeaf[] Leaves);
internal static class FiniteMipProof
{
    // Deliberately bounded proof family: all integer assignments, each remaining LP exactly certified.
    private static IEnumerable<LinearModel> Leaves(LinearModel m)
    {
        if(m.Variables.Length>256||m.Rows.Length>256)throw new NotSupportedException("finite proof model size");
        var ints=m.Variables.Select((v,j)=>(v,j)).Where(x=>x.v.Integer).ToArray();
        if(ints.Length==0||ints.Length>16)throw new NotSupportedException("finite integer profile");
        var lo=new long[ints.Length];var hi=new long[ints.Length];BigInteger count=1;
        for(int i=0;i<ints.Length;i++)
        {
            var v=ints[i].v;if(v.Lower is not {} l||v.Upper is not {} u)throw new NotSupportedException("unbounded integer domain");
            var a=l.Ceiling();var b=u.Floor();
            if(a>b||a<long.MinValue||b>long.MaxValue)throw new NotSupportedException("integer domain");
            count*=b-a+1;if(count>64)throw new NotSupportedException("finite leaf cap");
            lo[i]=(long)a;hi[i]=(long)b;
        }
        var state=lo.ToArray();
        for(;;)
        {
            var vars=m.Variables.ToArray();
            for(int i=0;i<ints.Length;i++){int j=ints[i].j;Q v=state[i];vars[j]=vars[j] with{Lower=v,Upper=v};}
            yield return m with{Variables=vars};
            int k=state.Length-1;while(k>=0&&state[k]==hi[k]){state[k]=lo[k];k--;}
            if(k<0)yield break;
            state[k]++;
        }
    }
    internal static (Q[] X,FiniteProof Proof) Produce(LinearModel m,bool allowInfeasible=true)
    {
        var leaves=new List<FixedLeaf>();Q[]? best=null;Q? value=null;
        foreach(var leaf in Leaves(m))
        {
            try
            {
                var (x,y)=MipRecovery.Lp(leaf,1);
                var r=ExactLinear.Check(leaf,x,y);
                if(r.Status!=Verdict.ProvenOptimal)throw new NotSupportedException("leaf not exactly optimal");
                leaves.Add(new(x.Select(q=>q.ToString()).ToArray(),y.Select(q=>q.ToString()).ToArray()));
                if(value is null||(m.Maximize?r.Objective>value:r.Objective<value)){best=x;value=r.Objective;}
            }
            catch(Exception e)when(allowInfeasible&&(e is ArgumentException or OverflowException or InvalidOperationException or NotSupportedException))
            {
                var y=ExactInfeasibleLeaf.Produce(leaf);
                leaves.Add(new([],y.Select(q=>q.ToString()).ToArray(),true));
            }
        }
        if(best is null)throw new NotSupportedException("all leaves infeasible; global status not implemented");
        return(best,new(leaves.ToArray()));
    }
    internal static Q Verify(LinearModel m,Q[] original,FiniteProof proof)
    {
        // Independent coverage check: decode ordinal in mixed radix, not the producer's iterator.
        var ids=Enumerable.Range(0,m.Variables.Length).Where(i=>m.Variables[i].Integer).ToArray();
        if(ids.Length is 0 or >16||m.Variables.Length>256||m.Rows.Length>256)throw new InvalidOperationException("finite profile");
        var lower=new BigInteger[ids.Length];var radix=new BigInteger[ids.Length];BigInteger count=1;
        for(int k=0;k<ids.Length;k++)
        {
            var v=m.Variables[ids[k]];
            if(v.Lower is not {} l||v.Upper is not {} u)throw new InvalidOperationException("integer interval");
            lower[k]=l.Ceiling();radix[k]=u.Floor()-lower[k]+1;
            if(radix[k]<1)throw new InvalidOperationException("empty domain");
            count*=radix[k];if(count>64)throw new InvalidOperationException("leaf budget");
        }
        if(count!=proof.Leaves.Length)throw new InvalidOperationException("leaf count");
        Q? best=null;
        for(int ordinal=0;ordinal<proof.Leaves.Length;ordinal++)
        {
            BigInteger rem=ordinal;var variables=m.Variables.ToArray();
            for(int k=ids.Length-1;k>=0;k--)
            {
                rem=BigInteger.DivRem(rem,radix[k],out var digit);
                var q=Q.Of(lower[k]+digit,1);int j=ids[k];
                variables[j]=variables[j] with{Lower=q,Upper=q};
            }
            var leaf=m with{Variables=variables};
            var p=proof.Leaves[ordinal];var x=p.X.Select(s=>ExactToken.Parse(s,true)).ToArray();var y=p.Y.Select(s=>ExactToken.Parse(s,true)).ToArray();
            if(p.Infeasible)
            {
                if(x.Length!=0||ExactLinear.Infeasible(leaf,y).Status!=Verdict.ProvenInfeasible)throw new InvalidOperationException("unproven infeasible leaf");
                continue;
            }
            var r=ExactLinear.Check(leaf,x,y);
            if(r.Status!=Verdict.ProvenOptimal)throw new InvalidOperationException("unproven leaf");
            if(best is null||(m.Maximize?r.Objective>best:r.Objective<best))best=r.Objective;
        }
        var full=ExactLinear.Check(m,original,null);
        if(full.Status!=Verdict.VerifiedFeasible||full.Objective!=best)throw new InvalidOperationException("global finite witness");
        return best!.Value;
    }
}
