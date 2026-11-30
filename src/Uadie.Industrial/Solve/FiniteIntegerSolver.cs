using IndustrialGeneralMath;
using WowDi.Research.Sparse;

namespace WowDi.IndustrialPlanning;
internal static class FiniteIntegerSolver
{
    internal static StudyRun Solve(IndustrialStudy study,LinearModel model,string goal,CancellationToken ct)
    {
        var values=new Q[model.Variables.Length];Q? best=null;Q[]? incumbent=null;
        // Matrix-side bounded enumeration, independent of source-side replay.
        void Walk(int j)
        {
            ct.ThrowIfCancellationRequested();
            if(j==values.Length)
            {
                foreach(var row in model.Rows)
                {
                    Q value=0;foreach(var (column,coefficient) in row.Terms)value+=values[column]*coefficient;
                    if(row.Lower is {} lo&&value<lo||row.Upper is {} hi&&value>hi)return;
                }
                Q cost=model.Offset;for(int i=0;i<values.Length;i++)cost+=values[i]*model.Variables[i].Cost;
                if(best is null||cost<best.Value){best=cost;incumbent=values.ToArray();}
                return;
            }
            var v=model.Variables[j];
            for(Q x=v.Lower!.Value;x<=v.Upper!.Value;x+=1){values[j]=x;Walk(j+1);}
        }
        Walk(0);
        var decisions=new Dictionary<string,Q>();
        if(incumbent is not null)for(int j=0;j<incumbent.Length;j++)if(incumbent[j]!=0)decisions.Add(model.Variables[j].Name,incumbent[j]);
        var proof=StudyVerifier.Evidence(study,goal,incumbent is null?"finite-infeasibility":"finite-plan",decisions,[]);
        var result=StudyVerifier.Verify(study,proof,ct);
        return new(result.Status,"finite-integer-enumeration",result,proof,[]);
    }
}
