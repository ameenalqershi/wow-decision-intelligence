using WowDi.Research.Sparse;
namespace WowDi.IndustrialPlanning;

public static class ParetoSolver
{
    public static ParetoRun Solve(ParetoModel model,int seconds=30,CancellationToken ct=default)
    {
        Admission.Require(seconds is >=1 and <=120,"Invalid Pareto deadline.");
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        using var linked=CancellationTokenSource.CreateLinkedTokenSource(ct,deadline.Token);
        var token=linked.Token;
        try
        {
            var s=model.Source;var d=s.Model;
            var models=s.Objectives.Select(g=>StudyCompiler.Compile(d,true,token,g=="min-net-cost",g.StartsWith("min-metric:",StringComparison.Ordinal)?g["min-metric:".Length..]:null)).ToArray();
            var m=models[0];var x=new Q[m.Variables.Length];var points=new List<ParetoPoint>();
            bool Weak(Q[] a,Q[] b){for(int i=0;i<a.Length;i++)if(a[i]>b[i])return false;return true;}
            void Walk(int j)
            {
                token.ThrowIfCancellationRequested();
                if(j<x.Length)
                {
                    var v=m.Variables[j];
                    for(Q q=v.Lower!.Value;q<=v.Upper!.Value;q+=1){x[j]=q;Walk(j+1);}
                    return;
                }
                foreach(var row in m.Rows)
                {
                    Q v=0;foreach(var (column,a) in row.Terms)v+=x[column]*a;
                    if(row.Lower is {} lo&&v<lo||row.Upper is {} hi&&v>hi)return;
                }
                var z=models.Select(p=>{
                    Q v=p.Offset;for(int i=0;i<x.Length;i++)v+=x[i]*p.Variables[i].Cost;return v;
                }).ToArray();
                // Maintain a nondominated set incrementally; ties need one witness.
                if(points.Any(p=>Weak(p.Values,z)))return;
                points.RemoveAll(p=>Weak(z,p.Values));
                var decisions=new Dictionary<string,Q>(StringComparer.Ordinal);
                for(int i=0;i<x.Length;i++)if(x[i]!=0)decisions.Add(m.Variables[i].Name,x[i]);
                points.Add(new(z,decisions));
            }
            Walk(0);
            if(points.Count>ParetoModel.MaximumPoints)return new("Unknown",Reason:"Pareto output point budget.");
            var proof=new ParetoProof("wowdi.industrial-pareto-proof/1",model.Hash,points.OrderBy(p=>ParetoModel.Key(p.Values),StringComparer.Ordinal).ToArray());
            if(StudyWire.Encode(proof).Length>ParetoModel.MaximumBytes)return new("Unknown",Reason:"Pareto proof byte budget.");
            var verdict=ParetoVerifier.Replay(model,proof,token);
            return new(verdict.Status,proof,verdict);
        }
        catch(OperationCanceledException)when(!ct.IsCancellationRequested){return new("Unknown",Reason:"Pareto deadline.");}
    }
}
