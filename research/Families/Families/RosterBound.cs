using Google.OrTools.LinearSolver;
using LpSolver = Google.OrTools.LinearSolver.Solver;
using WowDi.Research.Certificates;
using WowDi.Research.Sparse;

namespace WowDi.Research.Families;

/// <summary>Certified lower bound for the roster: the full integer model is written as an exact sparse model (the SAME
/// rules the verifier checks); GLOP solves its LP relaxation and only proposes duals; the exact safe bound
/// (Neumaier-Shcherbina box bound on the cleaned rational duals) turns them into a valid bound in rational arithmetic,
/// rounded up because every roster cost is an integer.</summary>
public static class RosterBound
{
    public static SparseModel Model(Roster r,out int[,,] xIdx,out int[,] shIdx)
    {
        var b=new SparseBuilder(r.Name,false);xIdx=new int[r.E,r.D,r.S];shIdx=new int[r.D,r.S];
        for(int e=0;e<r.E;e++)for(int d=0;d<r.D;d++)for(int s=0;s<r.S;s++)xIdx[e,d,s]=b.AddColumn(0,r.Unavailable[e,d]?0:1,true,r.Cost[e,d,s]);
        for(int d=0;d<r.D;d++)for(int s=0;s<r.S;s++)shIdx[d,s]=b.AddColumn(0,r.Need[d,s],true,r.ShortagePenalty);
        for(int e=0;e<r.E;e++)
        {
            for(int d=0;d<r.D;d++){var x=xIdx;var cols=Enumerable.Range(0,r.S).Select(s=>x[e,d,s]).ToArray();b.AddRow(cols,cols.Select(_=>1L).ToArray(),null,1);}
            {var x=xIdx;var cols=Enumerable.Range(0,r.D).SelectMany(d=>Enumerable.Range(0,r.S).Select(s=>x[e,d,s])).ToArray();b.AddRow(cols,cols.Select(_=>1L).ToArray(),null,r.MaxDays);}
            for(int d=1;d<r.D;d++)b.AddRow([xIdx[e,d-1,r.S-1],xIdx[e,d,0]],[1L,1L],null,1);
        }
        for(int d=0;d<r.D;d++)for(int s=0;s<r.S;s++)
        {var x=xIdx;var cols=Enumerable.Range(0,r.E).Select(e=>x[e,d,s]).Append(shIdx[d,s]).ToArray();b.AddRow(cols,cols.Select(_=>1L).ToArray(),r.Need[d,s],null);}
        return b.Build();
    }

    public sealed record Result(long? Bound,double LpValue,double Seconds,string Detail);

    public static Result Certify(Roster r)
    {
        var sw=System.Diagnostics.Stopwatch.StartNew();var m=Model(r,out _,out _);
        using var s=LpSolver.CreateSolver("GLOP")!;
        var v=new Variable[m.Columns];
        for(int j=0;j<m.Columns;j++)v[j]=s.MakeNumVar(m.ColLower[j]>=0?m.Pool[m.ColLower[j]].ToDouble():double.NegativeInfinity,m.ColUpper[j]>=0?m.Pool[m.ColUpper[j]].ToDouble():double.PositiveInfinity,"");
        var rows=new Constraint[m.Rows];
        for(int i=0;i<m.Rows;i++)
        {
            rows[i]=s.MakeConstraint(m.RowLower[i]>=0?m.Pool[m.RowLower[i]].ToDouble():double.NegativeInfinity,m.RowUpper[i]>=0?m.Pool[m.RowUpper[i]].ToDouble():double.PositiveInfinity);
            for(int k=m.RowStart[i];k<m.RowStart[i+1];k++)rows[i].SetCoefficient(v[m.ColIndex[k]],m.Pool[m.ValueIndex[k]].ToDouble());
        }
        for(int j=0;j<m.Columns;j++)if(m.Objective[j]>=0)s.Objective().SetCoefficient(v[j],m.Pool[m.Objective[j]].ToDouble());
        s.Objective().SetMinimization();
        if(s.Solve()!=LpSolver.ResultStatus.OPTIMAL)return new(null,double.NaN,sw.Elapsed.TotalSeconds,"LP not solved to optimality");
        var y=rows.Select(c=>c.DualValue()).ToArray();
        var cert=SafeBound.Cleaned(m,y);
        if(cert.Bound is not {} q)return new(null,s.Objective().Value(),sw.Elapsed.TotalSeconds,"no finite safe bound");
        return new((long)q.Ceiling(),s.Objective().Value(),sw.Elapsed.TotalSeconds,cert.Method);
    }
}
