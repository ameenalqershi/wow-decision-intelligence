using System.Diagnostics;
using System.Numerics;
using IndustrialGeneralMath;
using WowDi.Research.Sparse;

internal sealed record BranchNode(string Kind,int Column=-1,string? Cut=null,string[]? X=null,string[]? Y=null);
internal sealed record BranchProof(BranchNode[] Nodes);
internal static class BranchProducer
{
    internal static BranchProof Produce(LinearModel source,Q[] incumbent,int maxNodes=511,double seconds=8,bool mostFractional=false)
    {
        if(source.Variables.Length>256||source.Rows.Length>256||source.Variables.Count(v=>v.Integer)>128||maxNodes is <1 or >4095||seconds<=0||seconds>30)
            throw new NotSupportedException("tree profile");
        var incumbentReceipt=ExactLinear.Check(source,incumbent,null);
        if(incumbentReceipt.Status!=Verdict.VerifiedFeasible||incumbentReceipt.Objective is not {} value)throw new InvalidOperationException("incumbent");
        if(source.Variables.Where(v=>v.Integer).Any(v=>v.Lower is null||v.Upper is null))throw new NotSupportedException("finite integer domains");
        var nodes=new List<BranchNode>();var sw=Stopwatch.StartNew();
        void Visit(LinearModel m,int depth)
        {
            if(depth>96||nodes.Count>=maxNodes||sw.Elapsed.TotalSeconds>=seconds)throw new NotSupportedException("tree budget");
            var relaxed=m with{Variables=m.Variables.Select(v=>v with{Integer=false}).ToArray()};
            (Q[] X,Q[] Y) lp;
            try{lp=MipRecovery.Lp(relaxed,Math.Min(1,Math.Max(.01,seconds-sw.Elapsed.TotalSeconds)));}
            catch(Exception ex)when(ex is ArgumentException or OverflowException or InvalidOperationException or NotSupportedException)
            {
                var f=ExactInfeasibleLeaf.Produce(relaxed);
                nodes.Add(new("infeasible",Y:f.Select(q=>q.ToString()).ToArray()));return;
            }
            var cert=ExactLinear.Check(relaxed,lp.X,lp.Y);
            if(cert.Bound is {} bound&&(source.Maximize?bound<=value:bound>=value))
            {nodes.Add(new("bound",X:lp.X.Select(q=>q.ToString()).ToArray(),Y:lp.Y.Select(q=>q.ToString()).ToArray()));return;}
            if(cert.Status!=Verdict.ProvenOptimal)throw new NotSupportedException("uncertified relaxation");
            // Select first fractional integer column admitting both nonempty integer child domains.
            int j=-1;Q cut=0,best=-1;
            for(int k=0;k<m.Variables.Length;k++)
            {
                var v=m.Variables[k];if(!v.Integer||lp.X[k].IsInteger)continue;
                var a=lp.X[k].Floor();
                if(v.Lower!.Value.Ceiling()<=a&&a<v.Upper!.Value.Floor()){Q fraction=lp.X[k]-Q.Of(a,1);Q distance=fraction<1-fraction?fraction:1-fraction;if(distance>best){j=k;cut=Q.Of(a,1);best=distance;}if(!mostFractional)break;}
            }
            if(j<0)throw new NotSupportedException("no strict integer split / better incumbent");
            nodes.Add(new("split",j,cut.ToString()));
            var left=m.Variables.ToArray();left[j]=left[j] with{Upper=cut};
            var right=m.Variables.ToArray();right[j]=right[j] with{Lower=cut+1};
            Visit(m with{Variables=left},depth+1);
            Visit(m with{Variables=right},depth+1);
        }
        Visit(source,0);
        if(sw.Elapsed.TotalSeconds>seconds)throw new NotSupportedException("tree deadline");
        return new(nodes.ToArray());
    }
}
internal static class BranchVerifier
{
    // Preorder reconstruction from source. No producer calls, no native solver.
    internal static Q Check(LinearModel source,Q[] incumbent,BranchProof proof)
    {
        if(source.Variables.Length>256||source.Rows.Length>256||proof.Nodes.Length is <1 or >4095||
           source.Variables.Count(v=>v.Integer)>128||source.Variables.Where(v=>v.Integer).Any(v=>v.Lower is null||v.Upper is null))
            throw new InvalidOperationException("tree profile");
        var full=ExactLinear.Check(source,incumbent,null);
        if(full.Status!=Verdict.VerifiedFeasible||full.Objective is not {} objective)throw new InvalidOperationException("original incumbent");
        var stack=new Stack<(Variable[] Variables,int Depth)>();stack.Push((source.Variables.ToArray(),0));
        foreach(var node in proof.Nodes)
        {
            if(!stack.TryPop(out var work)||work.Depth>96)throw new InvalidOperationException("tree coverage");
            var model=source with{Variables=work.Variables};
            if(node.Kind=="split")
            {
                if(node.Column<0||node.Column>=work.Variables.Length||node.Cut is null||node.X is not null||node.Y is not null)throw new InvalidOperationException("split schema");
                var v=work.Variables[node.Column];Q k=ExactToken.Parse(node.Cut,true);
                if(!v.Integer||!k.IsInteger||v.Lower is not {} l||v.Upper is not {} u||k.N<l.Ceiling()||k.N>=u.Floor())throw new InvalidOperationException("invalid integer partition");
                var low=work.Variables.ToArray();var high=work.Variables.ToArray();
                low[node.Column]=v with{Upper=k};high[node.Column]=v with{Lower=k+1};
                stack.Push((high,work.Depth+1));stack.Push((low,work.Depth+1));continue;
            }
            if(node.Column!=-1||node.Cut is not null||node.Y is null||node.Y.Length!=source.Rows.Length)throw new InvalidOperationException("leaf schema");
            var y=node.Y.Select(t=>ExactToken.Parse(t,true)).ToArray();
            if(node.Kind=="infeasible")
            {
                if(node.X is not null||ExactLinear.Infeasible(model,y).Status!=Verdict.ProvenInfeasible)throw new InvalidOperationException("infeasible leaf");
            }
            else if(node.Kind=="bound")
            {
                if(node.X is null||node.X.Length!=source.Variables.Length)throw new InvalidOperationException("bound witness shape");
                var x=node.X.Select(t=>ExactToken.Parse(t,true)).ToArray();
                var relaxation=model with{Variables=work.Variables.Select(v=>v with{Integer=false}).ToArray()};
                var receipt=ExactLinear.Check(relaxation,x,y);
                if(receipt.Status is not (Verdict.ProvenOptimal or Verdict.CertifiedGap)||receipt.Bound is not {} b||
                    (source.Maximize?b>objective:b<objective))throw new InvalidOperationException("insufficient bound");
            }
            else throw new InvalidOperationException("unknown leaf");
        }
        if(stack.Count!=0)throw new InvalidOperationException("missing branch");
        return objective;
    }
}
