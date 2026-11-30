using System.Diagnostics;
using Highs;
using IndustrialGeneralMath;
using WowDi.Research.Sparse;
namespace WowDi.IndustrialPlanning;

public static partial class StudySolver
{
    private static StudyRun? TryBranchProof(IndustrialStudy study,LinearModel source,StudyRun? incumbent,string goal,double seconds,CancellationToken ct,Func<Q[],bool,Q[]>? lift=null)
    {
        if(seconds<=0||source.Variables.Length>512||source.Rows.Length>1024)return null;
        var sw=Stopwatch.StartNew();var nodes=new List<IndustrialBranchNode>();
        Q? objective=incumbent?.Result?.Objective;
        double Remaining()=>seconds-sw.Elapsed.TotalSeconds;
        Dictionary<string,Q> Prices(Q[] y,bool exclusion=false)
        {
            var lifted=lift is null?y:lift(y,exclusion);
            return source.Rows.Select((r,i)=>(r.Name,Y:lifted[i])).Where(p=>p.Y!=0).ToDictionary(p=>p.Name,p=>p.Y,StringComparer.Ordinal);
        }
        void Visit(LinearModel m,int depth)
        {
            ct.ThrowIfCancellationRequested();
            if(depth>IndustrialBranchVerifier.DepthLimit||nodes.Count>=IndustrialBranchVerifier.NodeLimit||Remaining()<=.01)throw new NotSupportedException("Branch budget.");
            var relaxed=m with{Variables=m.Variables.Select(v=>v with{Integer=false}).ToArray()};
            using var lp=Open(relaxed,false,Math.Min(2,Remaining()),ct);
            if(lp.GetModelStatus()==HighsModelStatus.kInfeasible)
            {
                if(Remaining()<=.01)throw new NotSupportedException("Branch deadline.");
                var elastic=Elastic(relaxed,ct);
                using var phase=Open(elastic,false,Math.Min(2,Remaining()),ct);
                foreach(var p in Proposals(elastic,phase,ct))
                    if(ExactLinear.Infeasible(relaxed,p.Y).Status==Verdict.ProvenInfeasible)
                    {nodes.Add(new("infeasible",Multipliers:Prices(p.Y,true)));return;}
                throw new NotSupportedException("Unproven infeasible leaf.");
            }
            (Q[] X,Q[] Y)? optimum=null;
            foreach(var p in Proposals(relaxed,lp,ct))
            {
                var check=ExactLinear.Check(relaxed,p.X,p.Y);
                if(objective is {} z&&check.Bound is {} b&&b>=z&&check.Status is Verdict.ProvenOptimal or Verdict.CertifiedGap)
                {nodes.Add(new("bound",Multipliers:Prices(p.Y)));return;}
                if(check.Status==Verdict.ProvenOptimal)optimum=p;
            }
            if(optimum is not {} opt)throw new NotSupportedException("Unproven relaxation.");
            int col=-1;Q cut=0;
            for(int j=0;j<m.Variables.Length;j++)
            {
                var v=m.Variables[j];
                if(!v.Integer||opt.X[j].IsInteger)continue;
                Q k=Q.Of(opt.X[j].Floor(),1);
                if(k>=v.Lower!.Value&&k<v.Upper!.Value){col=j;cut=k;break;}
            }
            if(col<0)throw new NotSupportedException("No split or better incumbent.");
            var variable=m.Variables[col];
            nodes.Add(new("split",variable.Name["activity|".Length..],cut));
            var lo=m.Variables.ToArray();var hi=m.Variables.ToArray();
            lo[col]=variable with{Upper=cut};hi[col]=variable with{Lower=cut+1};
            Visit(m with{Variables=lo},depth+1);Visit(m with{Variables=hi},depth+1);
        }
        try
        {
            Visit(source,0);
            if(Remaining()<=0)return null;
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(Remaining()));
            using var linked=CancellationTokenSource.CreateLinkedTokenSource(ct,timeout.Token);
            var proof=StudyVerifier.Evidence(study,goal,incumbent is null?"branch-infeasibility":"branch-plan",incumbent?.Evidence?.Decisions??[],[]) with{Branches=nodes.ToArray()};
            var verdict=StudyVerifier.Verify(study,proof,linked.Token);
            return new(verdict.Status,"exact-integer-branch-tree",verdict,proof,[]);
        }
        catch(OperationCanceledException)when(!ct.IsCancellationRequested){return null;}
        catch(Exception e)when(e is StudyException or InvalidOperationException or NotSupportedException or ArithmeticException or ArgumentException){return null;}
    }
}
