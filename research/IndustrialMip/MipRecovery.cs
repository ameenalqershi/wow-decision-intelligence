using System.Numerics;
using Highs;
using IndustrialGeneralMath;
using WowDi.Research.Sparse;
internal static class MipRecovery
{
    internal static (Q[] X,Q[] Y) Lp(LinearModel m,double seconds=2)
    {
        using var h=Open(m,false,seconds);
        if(h.GetModelStatus()!=HighsModelStatus.kOptimal)throw new NotSupportedException("LP basis unavailable");
        return BasisRecovery.Recover(m,h.getBasis());
    }
    private static HighsLpSolver Open(LinearModel m,bool mip,double seconds)
    {
        var starts=new int[m.Rows.Length];var cols=new List<int>();var values=new List<double>();
        for(int i=0;i<m.Rows.Length;i++){starts[i]=cols.Count;foreach(var (j,a) in m.Rows[i].Terms){cols.Add(j);values.Add(a.ToDouble());}}
        var native=new HighsModel(m.Variables.Select(v=>v.Cost.ToDouble()).ToArray(),
            m.Variables.Select(v=>v.Lower?.ToDouble()??-1e30).ToArray(),m.Variables.Select(v=>v.Upper?.ToDouble()??1e30).ToArray(),
            m.Rows.Select(r=>r.Lower?.ToDouble()??-1e30).ToArray(),m.Rows.Select(r=>r.Upper?.ToDouble()??1e30).ToArray(),
            starts,cols.ToArray(),values.ToArray(),mip?m.Variables.Select(v=>v.Integer?1:0).ToArray():null,m.Offset.ToDouble(),
            HighsMatrixFormat.kRowwise,m.Maximize?HighsObjectiveSense.kMaximize:HighsObjectiveSense.kMinimize);
        var h=new HighsLpSolver();
        try{
            h.setBoolOptionValue("output_flag",0);h.setIntOptionValue("threads",1);h.setIntOptionValue("random_seed",1);h.setDoubleOptionValue("time_limit",seconds);
            var status=mip?h.passMip(native):h.passLp(native);if(status==HighsStatus.kError)throw new InvalidOperationException("native admission");
            h.run();return h;
        }catch{h.Dispose();throw;}
    }
    internal static (Q[] X,Q[] Y) Propose(LinearModel m,double seconds=4)
    {
        // Only original relaxation duals may bound the original MILP.
        Q[] y=new Q[m.Rows.Length];
        try{var lp=Lp(m);y=lp.Y;if(ExactLinear.Check(m,lp.X,y).Status==Verdict.ProvenOptimal)return lp;}
        catch(Exception e)when(e is ArgumentException or OverflowException or InvalidOperationException or NotSupportedException){}
        using var h=Open(m,true,seconds);
        var x=h.getSolution().colvalue;
        if(x is null||x.Length!=m.Variables.Length||x.Any(v=>!double.IsFinite(v)))throw new NotSupportedException("MIP proposal unavailable");
        var fixedVars=m.Variables.Select((v,j)=>{
            if(!v.Integer)return v;
            var q=Q.FromDouble(Math.Round(x[j]));
            if(!q.IsInteger||v.Lower is {} l&&q<l||v.Upper is {} u&&q>u)throw new InvalidOperationException("integer proposal outside bounds");
            return v with{Lower=q,Upper=q};
        }).ToArray();
        var fixedModel=m with{Variables=fixedVars};
        var repaired=Lp(fixedModel);
        if(ExactLinear.Check(m,repaired.X,null).Status!=Verdict.VerifiedFeasible)throw new InvalidOperationException("repair rejected");
        return(repaired.X,y);
    }
}
