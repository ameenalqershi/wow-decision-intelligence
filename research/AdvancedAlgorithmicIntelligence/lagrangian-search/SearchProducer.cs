using IndustrialGeneralMath;
using WowDi.Research.Sparse;
using AdvancedResearch.Blocks;
namespace AdvancedResearch.Search;
internal sealed record SearchResult(SearchCertificate Certificate,SearchReceipt Receipt,Q ZeroBound,int Candidates,bool BreakpointsComplete,long Work,int Repairs);
internal static class SearchProducer
{
    internal const int MaxCandidates=128,MaxOptions=200_000;
    internal const long MaxWork=10_000_000;
    private sealed record Option(Q Cost,Q Activity,Q[] Values);
    private sealed record Local(int[] Columns,List<Option> Options);
    private sealed class Limit:Exception {}
    internal static SearchResult? Discover(LinearModel m,BlockPlan p,CancellationToken ct)
    {
        if(BlockProof.Verify(m,p,ct) is null)return null;
        var linking=Enumerable.Range(0,m.Rows.Length).Where(i=>p.RowOwner[i]<0).ToArray();
        if(linking.Length!=1)return null;
        int master=linking[0];var row=m.Rows[master];
        Q sense=m.Maximize?-1:1;long work=0;int repairs=0;
        void Tick(){ct.ThrowIfCancellationRequested();if(++work>MaxWork)throw new Limit();}
        try
        {
            var cols=Enumerable.Range(0,p.BlockCount).Select(_=>new List<int>()).ToArray();
            var rows=Enumerable.Range(0,p.BlockCount).Select(_=>new List<LinearRow>()).ToArray();
            var coeff=new Q[m.Variables.Length];foreach(var (j,a) in row.Terms)coeff[j]=a;
            for(int j=0;j<coeff.Length;j++){Tick();cols[p.ColumnOwner[j]].Add(j);}
            for(int i=0;i<m.Rows.Length;i++){Tick();if(i!=master)rows[p.RowOwner[i]].Add(m.Rows[i]);}
            var locals=new List<Local>();var values=new Q[coeff.Length];var lower=new Q[coeff.Length];var upper=new Q[coeff.Length];
            int totalOptions=0;long assignments=0;
            for(int b=0;b<cols.Length;b++)
            {
                Tick();var js=cols[b];if(js.Count>BlockBound.MaxBlockColumns)return null;
                long count=1;
                foreach(int j in js)
                {
                    var v=m.Variables[j];if(!v.Integer||v.Lower is not {} l||v.Upper is not {} u)return null;
                    var lo=l.Ceiling();var hi=u.Floor();if(lo<long.MinValue||hi>long.MaxValue||hi<lo||hi-lo>=BlockBound.MaxBlockAssignments)return null;
                    long width=(long)(hi-lo+1);if(count>BlockBound.MaxBlockAssignments/width)return null;
                    count*=width;values[j]=lower[j]=(long)lo;upper[j]=(long)hi;
                }
                if(assignments+count>BlockBound.MaxAssignments)return null;assignments+=count;
                // For identical master activity, retain only the lowest normalized cost.
                var options=new Dictionary<Q,Option>();
                for(long k=0;k<count;k++)
                {
                    Tick();bool ok=true;
                    foreach(var r in rows[b])
                    {
                        Tick();Q z=0;foreach(var (j,a) in r.Terms){Tick();z+=a*values[j];}
                        if(r.Lower is {} l&&z<l||r.Upper is {} u&&z>u){ok=false;break;}
                    }
                    if(ok)
                    {
                        Q cost=0,activity=0;foreach(int j in js){Tick();cost+=sense*m.Variables[j].Cost*values[j];activity+=coeff[j]*values[j];}
                        if(!options.TryGetValue(activity,out var old)||cost<old.Cost)
                            options[activity]=new(cost,activity,js.Select(j=>values[j]).ToArray());
                        if(totalOptions+options.Count>MaxOptions)return null;
                    }
                    if(k+1<count)foreach(int j in js){Tick();if(values[j]<upper[j]){values[j]+=1;break;}values[j]=lower[j];}
                }
                if(options.Count==0)return null;
                totalOptions+=options.Count;locals.Add(new(js.ToArray(),options.Values.OrderBy(o=>o.Activity).ToList()));
            }
            // A concave piecewise-linear single-master dual; all pairwise intersections
            // include all possible breakpoints. Truncation is explicit and safe.
            var candidates=new SortedSet<Q>{0};bool complete=true;long pairWork=0;
            foreach(var local in locals)
            {
                var opts=local.Options;
                for(int i=0;i<opts.Count;i++)
                {
                    for(int j=i+1;j<opts.Count;j++)
                    {
                        Tick();if(++pairWork>1_000_000){complete=false;goto CandidateDone;}
                        Q y=(opts[j].Cost-opts[i].Cost)/(opts[j].Activity-opts[i].Activity);
                        if(y.Sign>0&&row.Lower is null||y.Sign<0&&row.Upper is null)continue;
                        if(!candidates.Contains(y)&&candidates.Count>=MaxCandidates){complete=false;goto CandidateDone;}
                        candidates.Add(y);
                    }
                }
            }
            CandidateDone:
            Q? best=null,zero=null;Q bestY=0;int[]? bestSelection=null;Q? primalCost=null;Q[]? primal=null;
            Q Violation(Q a)=>row.Lower is {} l&&a<l?l-a:row.Upper is {} u&&a>u?a-u:0;
            void Repair(int[] selection)
            {
                Q activity=0;for(int b=0;b<locals.Count;b++){Tick();activity+=locals[b].Options[selection[b]].Activity;}
                // One pass; choose switch with best normalized cost per violation reduction.
                // Only strictly improving violations, never assert completeness.
                for(int b=0;b<locals.Count&&Violation(activity)>0;b++)
                {
                    Tick();var local=locals[b];var old=local.Options[selection[b]];Q current=Violation(activity);int chosen=-1;Q? rate=null;
                    for(int j=0;j<local.Options.Count;j++)
                    {
                        Tick();var o=local.Options[j];Q gain=current-Violation(activity-old.Activity+o.Activity);
                        if(gain<=0)continue;Q ratio=(o.Cost-old.Cost)/gain;
                        if(rate is null||ratio<rate.Value){rate=ratio;chosen=j;}
                    }
                    if(chosen>=0){activity+=local.Options[chosen].Activity-old.Activity;selection[b]=chosen;repairs++;}
                }
                if(Violation(activity)!=0)return;
                Q[] x=new Q[m.Variables.Length];
                for(int b=0;b<locals.Count;b++)
                {
                    var local=locals[b];var o=local.Options[selection[b]];
                    for(int j=0;j<local.Columns.Length;j++){Tick();x[local.Columns[j]]=o.Values[j];}
                }
                var rec=ExactLinear.Check(m,x,null);
                if(rec.Status==Verdict.VerifiedFeasible&&rec.Objective is {} z&&(primalCost is null||sense*z<sense*primalCost.Value)){primalCost=z;primal=x;}
            }
            // Evaluate zero first so a baseline is always available if the search completes.
            foreach(Q y in candidates.OrderBy(q=>q==0?0:1).ThenBy(q=>q))
            {
                Tick();Q val=sense*m.Offset;
                if(y!=0)val+=y*(y.Sign>0?row.Lower!.Value:row.Upper!.Value);
                var selected=new int[locals.Count];
                for(int b=0;b<locals.Count;b++)
                {
                    Tick();Q? min=null;var opts=locals[b].Options;
                    for(int i=0;i<opts.Count;i++){Tick();Q z=opts[i].Cost-y*opts[i].Activity;if(min is null||z<min.Value){min=z;selected[b]=i;}}
                    val+=min!.Value;
                }
                if(y==0)zero=val;
                if(best is null||val>best.Value){best=val;bestY=y;bestSelection=selected;}
                if(y==0)Repair((int[])selected.Clone());
            }
            Repair((int[])bestSelection!.Clone());
            var multipliers=new Q[m.Rows.Length];multipliers[master]=bestY;
            var cert=new SearchCertificate(p,multipliers,primal);
            var verified=SearchProof.Verify(m,cert,ct);
            if(verified is null||verified.Bound!=sense*best!.Value)return null;
            return new(cert,verified,sense*zero!.Value,candidates.Count,complete,work,repairs);
        }
        catch(Limit){return null;}
        catch(OverflowException){return null;}
    }
}
