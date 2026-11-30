using System.Text.Json;
using Highs;
using IndustrialGeneralMath;
using WowDi.Research.Sparse;
internal static class PivotDirected
{
    internal static void Run()
    {
        int checks=0,totalPivots=0,columnPivots=0,rowPivots=0,flips=0,refusals=0;
        var rng=new Random(20261130);
        for(int seed=0;seed<180;seed++)
        {
            bool max=seed%2==0;Q sign=max?-1:1;
            int family=seed%3;
            Q d=Q.Of(rng.Next(1,20),7),cost=Q.Of(rng.Next(1,20),11),offset=Q.Of(seed%9-4,13);
            LinearModel m;Q expected;
            if(family==0)
            {
                m=new(max,offset,[new("x",0,d,false,sign*cost),new("y",0,d,false,sign*2*cost)],[new("eq",d,d,[(0,1),(1,1)])]);
                expected=offset+sign*cost*d;
            }
            else if(family==1)
            {
                m=new(max,offset,[new("x",0,2*d,false,-sign*cost)],[new("row",d,null,[(0,1)])]);expected=offset-sign*cost*2*d;
            }
            else
            {
                m=new(max,offset,[new("x",0,d,false,-sign*cost),new("y",0,1,false,0)],[new("row",0,null,[(0,1),(1,1)])]);expected=offset-sign*cost*d;
            }
            var start=new int[m.Rows.Length];var ids=m.Rows[0].Terms.Select(t=>t.Column).ToArray();
            var native=new HighsModel(m.Variables.Select(v=>v.Cost.ToDouble()).ToArray(),m.Variables.Select(v=>v.Lower!.Value.ToDouble()).ToArray(),m.Variables.Select(v=>v.Upper!.Value.ToDouble()).ToArray(),
                m.Rows.Select(v=>v.Lower!.Value.ToDouble()).ToArray(),m.Rows.Select(v=>v.Upper?.ToDouble()??1e30).ToArray(),start,ids,m.Rows[0].Terms.Select(t=>t.Value.ToDouble()).ToArray(),null,offset.ToDouble(),HighsMatrixFormat.kRowwise,max?HighsObjectiveSense.kMaximize:HighsObjectiveSense.kMinimize);
            using var h=new HighsLpSolver();h.setBoolOptionValue("output_flag",0);h.setIntOptionValue("threads",1);
            h.passLp(native);h.run();var b=h.getBasis();
            // Intentionally supply an exact feasible but suboptimal basis instead of the native optimum.
            Array.Fill(b.colbasisstatus,HighsBasisStatus.kLower);b.rowbasisstatus[0]=HighsBasisStatus.kLower;
            if(family==0)b.colbasisstatus[1]=HighsBasisStatus.kBasic;
            else if(family==1)b.colbasisstatus[0]=HighsBasisStatus.kBasic;
            else b.rowbasisstatus[0]=HighsBasisStatus.kBasic;
            var initial=BasisRecovery.Recover(m,b);var old=ExactLinear.Check(m,initial.X,initial.Y);
            if(old.Status is not(Verdict.CertifiedGap or Verdict.VerifiedFeasible)||old.Objective==expected)throw new Exception("nonoptimal fixture");
            var result=ExactPivot.Solve(m,b);
            var proof=ExactLinear.Check(m,result.X,result.Y);
            if(proof.Status!=Verdict.ProvenOptimal||proof.Objective!=expected||result.Pivots!=1)throw new Exception("pivot oracle");
            checks++;totalPivots+=result.Pivots;
            if(family==0)columnPivots++;else if(family==1)rowPivots++;else flips++;
            var wrong=result.Y.ToArray();wrong[0]+=1;
            if(ExactLinear.Check(m,result.X,wrong).Status==Verdict.ProvenOptimal&&family==1)throw new Exception("bad dual");
            // force infeasible initial basis for equality family by putting both columns at zero.
            if(family==0){Array.Fill(b.colbasisstatus,HighsBasisStatus.kLower);b.rowbasisstatus[0]=HighsBasisStatus.kBasic;bool refused=false;try{_=ExactPivot.Solve(m,b);}catch(NotSupportedException){refused=true;}if(!refused)throw new Exception("infeasible initial basis");refusals++;}
        }
        Console.WriteLine(JsonSerializer.Serialize(new{checks,totalPivots,columnPivots,rowPivots,flips,refusals,valid=true}));
    }
}
