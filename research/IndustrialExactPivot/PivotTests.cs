using System.Text.Json;
using Highs;
using IndustrialGeneralMath;
using WowDi.Research.Sparse;
internal static class PivotTests
{
    internal static (Q[] X,Q[] Y,int Pivots,string Initial) Repair(LinearModel m)
    {
        var start=new int[m.Rows.Length];var col=new List<int>();var val=new List<double>();
        for(int i=0;i<m.Rows.Length;i++){start[i]=col.Count;foreach(var(j,a) in m.Rows[i].Terms){col.Add(j);val.Add(a.ToDouble());}}
        var native=new HighsModel(m.Variables.Select(v=>v.Cost.ToDouble()).ToArray(),
            m.Variables.Select(v=>v.Lower?.ToDouble()??-1e30).ToArray(),m.Variables.Select(v=>v.Upper?.ToDouble()??1e30).ToArray(),
            m.Rows.Select(v=>v.Lower?.ToDouble()??-1e30).ToArray(),m.Rows.Select(v=>v.Upper?.ToDouble()??1e30).ToArray(),
            start,col.ToArray(),val.ToArray(),null,m.Offset.ToDouble(),HighsMatrixFormat.kRowwise,m.Maximize?HighsObjectiveSense.kMaximize:HighsObjectiveSense.kMinimize);
        using var h=new HighsLpSolver();h.setBoolOptionValue("output_flag",0);h.setIntOptionValue("threads",1);h.setIntOptionValue("random_seed",1);h.setDoubleOptionValue("time_limit",2);
        if(h.passLp(native)==HighsStatus.kError)throw new InvalidOperationException("native admission");h.run();
        if(h.GetModelStatus()!=HighsModelStatus.kOptimal)throw new NotSupportedException("initial basis");
        var basis=h.getBasis();var initial=BasisRecovery.Recover(m,basis);var b=ExactLinear.Check(m,initial.X,initial.Y);
        var result=ExactPivot.Solve(m,basis);
        return(result.X,result.Y,result.Pivots,b.Status.ToString());
    }
    internal static void Run(string[] args)
    {
        if(args is ["pivot-directed"]){PivotDirected.Run();return;}
        if(args is ["pivot-integrated",var input,var receiptPath])
        {
            var sourceModel=StrictMps.Read(input);var before=new IndustrialUnified().Decide(sourceModel.Model);var after=new IndustrialUnified(pivotEnabled:true).Decide(sourceModel.Model);
            IndustrialUnified.Replay(sourceModel.Model,after);using var stream=new FileStream(receiptPath,FileMode.CreateNew);JsonSerializer.Serialize(stream,new{profile="explicit-upper-v1",source=sourceModel.SourceSha256,semantic=sourceModel.SemanticSha256,receipt=after},CertifiedQuotient.Json);
            Console.WriteLine(JsonSerializer.Serialize(new{before=before.Status,after=after.Status,after.Objective,after.Bound}));return;
        }
        if(args is ["pivot-public",var source,var dest])
        {
            var s=StrictMps.Read(source);var m=s.Model;
            var r=Repair(m);var checkedResult=ExactLinear.Check(m,r.X,r.Y);
            using var f=new FileStream(dest,FileMode.CreateNew);
            JsonSerializer.Serialize(f,new{source=s.SourceSha256,semantic=s.SemanticSha256,kind="optimality",primal=m.Variables.Select((v,j)=>(v.Name,Value:r.X[j].ToString())).ToDictionary(x=>x.Name,x=>x.Value),dual=m.Rows.Select((v,j)=>(v.Name,Value:r.Y[j].ToString())).ToDictionary(x=>x.Name,x=>x.Value)},CertifiedQuotient.Json);
            Console.WriteLine(JsonSerializer.Serialize(new{initial=r.Initial,r.Pivots,status=checkedResult.Status.ToString(),objective=checkedResult.Objective?.ToString(),bound=checkedResult.Bound?.ToString()}));return;
        }
        throw new ArgumentException("pivot command");
    }
}
