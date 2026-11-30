using IndustrialGeneralMath;
using WowDi.Research.Sparse;
internal static class ExactInfeasibleLeaf
{
    // A common nonnegative violation variable makes the row system feasible for any point in the box.
    // A positive exact minimum gives a contradiction on the original system.
    internal static Q[] Produce(LinearModel m)
    {
        int n=m.Variables.Length;
        var vars=m.Variables.Select(v=>v with{Cost=Q.Zero}).Append(new Variable("__violation",0,null,false,1)).ToArray();
        var rows=new List<LinearRow>();var map=new List<int>();
        for(int i=0;i<m.Rows.Length;i++)
        {
            var r=m.Rows[i];
            if(r.Lower is {} lo){rows.Add(new("lo"+i,lo,null,r.Terms.Append((n,Q.One)).ToArray()));map.Add(i);}
            if(r.Upper is {} hi){rows.Add(new("hi"+i,null,hi,r.Terms.Append((n,-Q.One)).ToArray()));map.Add(i);}
        }
        var aux=new LinearModel(false,Q.Zero,vars,rows.ToArray());
        var (x,y)=MipRecovery.Lp(aux,1);
        var receipt=ExactLinear.Check(aux,x,y);
        if(receipt.Status!=Verdict.ProvenOptimal||receipt.Objective is not {} value||value.Sign<=0)throw new NotSupportedException("no exact positive violation proof");
        var original=new Q[m.Rows.Length];
        for(int i=0;i<y.Length;i++)original[map[i]]+=y[i];
        if(ExactLinear.Infeasible(m,original).Status!=Verdict.ProvenInfeasible)throw new NotSupportedException("original contradiction not proved");
        return original;
    }
}
