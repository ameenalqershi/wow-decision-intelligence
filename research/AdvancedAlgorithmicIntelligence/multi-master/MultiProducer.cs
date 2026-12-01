using IndustrialGeneralMath;
using WowDi.Research.Sparse;
using AdvancedResearch.Blocks;
using AdvancedResearch.Search;
namespace AdvancedResearch.Multi;
internal sealed record MultiResult(SearchCertificate Certificate,SearchReceipt Receipt,Q ZeroBound,int Evaluations,int Sweeps,int Repairs,bool Truncated,long Work);
internal static class MultiProducer
{
    internal const int MaxMasters=8,MaxCandidates=64,MaxSweeps=4,MaxOptions=200_000;
    internal const long MaxWork=10_000_000;
    private sealed record Option(Q Cost,Q[] Activity,Q[] Values);
    private sealed record Local(int[] Columns,List<Option> Options);
    private sealed class Limit:Exception {}
    internal static MultiResult? Discover(LinearModel m,BlockPlan p,CancellationToken ct)
    {
        if(BlockProof.Verify(m,p,ct) is null)return null;
        var master=Enumerable.Range(0,m.Rows.Length).Where(i=>p.RowOwner[i]<0).ToArray();
        int d=master.Length;if(d<2||d>MaxMasters)return null;
        Q sense=m.Maximize?-1:1;long work=0;int repairs=0,evaluations=0,sweeps=0;bool truncated=false;
        void Tick(){ct.ThrowIfCancellationRequested();if(++work>MaxWork)throw new Limit();}
        try
        {
            var cols=Enumerable.Range(0,p.BlockCount).Select(_=>new List<int>()).ToArray();
            var localRows=Enumerable.Range(0,p.BlockCount).Select(_=>new List<LinearRow>()).ToArray();
            var coeff=new Q[d,m.Variables.Length];
            for(int h=0;h<d;h++)foreach(var (j,a) in m.Rows[master[h]].Terms){Tick();coeff[h,j]=a;}
            for(int j=0;j<m.Variables.Length;j++){Tick();cols[p.ColumnOwner[j]].Add(j);}
            for(int i=0;i<m.Rows.Length;i++){Tick();if(p.RowOwner[i]>=0)localRows[p.RowOwner[i]].Add(m.Rows[i]);}
            var locals=new List<Local>();var values=new Q[m.Variables.Length];var lower=new Q[values.Length];var upper=new Q[values.Length];
            int totalOptions=0;long assignments=0;
            for(int b=0;b<cols.Length;b++)
            {
                Tick();var js=cols[b];if(js.Count>BlockBound.MaxBlockColumns)return null;long count=1;
                foreach(int j in js)
                {
                    var v=m.Variables[j];if(!v.Integer||v.Lower is not {} l||v.Upper is not {} u)return null;
                    var lo=l.Ceiling();var hi=u.Floor();if(lo<long.MinValue||hi>long.MaxValue||hi<lo||hi-lo>=BlockBound.MaxBlockAssignments)return null;
                    long width=(long)(hi-lo+1);if(count>BlockBound.MaxBlockAssignments/width)return null;
                    count*=width;values[j]=lower[j]=(long)lo;upper[j]=(long)hi;
                }
                if(assignments+count>BlockBound.MaxAssignments)return null;assignments+=count;
                var opts=new Dictionary<string,Option>(StringComparer.Ordinal);
                for(long k=0;k<count;k++)
                {
                    Tick();bool ok=true;
                    foreach(var r in localRows[b])
                    {
                        Tick();Q z=0;foreach(var (j,a) in r.Terms){Tick();z+=a*values[j];}
                        if(r.Lower is {} l&&z<l||r.Upper is {} u&&z>u){ok=false;break;}
                    }
                    if(ok)
                    {
                        Q cost=0;var a=new Q[d];
                        foreach(int j in js){Tick();cost+=sense*m.Variables[j].Cost*values[j];for(int h=0;h<d;h++){Tick();a[h]+=coeff[h,j]*values[j];}}
                        string key=string.Join(";",a.Select(x=>x.ToString()));
                        if(!opts.TryGetValue(key,out var old)||cost<old.Cost)opts[key]=new(cost,a,js.Select(j=>values[j]).ToArray());
                        if(totalOptions+opts.Count>MaxOptions)return null;
                    }
                    if(k+1<count)foreach(int j in js){Tick();if(values[j]<upper[j]){values[j]+=1;break;}values[j]=lower[j];}
                }
                if(opts.Count==0)return null;totalOptions+=opts.Count;locals.Add(new(js.ToArray(),opts.Values.ToList()));
            }
            Q Reduced(Option o,Q[] y,int skip=-1)
            {
                Q z=o.Cost;for(int h=0;h<d;h++){Tick();if(h!=skip)z-=y[h]*o.Activity[h];}return z;
            }
            (Q Bound,int[] Selected) Evaluate(Q[] y)
            {
                evaluations++;Q val=sense*m.Offset;var selected=new int[locals.Count];
                for(int h=0;h<d;h++)
                {
                    Tick();if(y[h]!=0){var r=m.Rows[master[h]];val+=y[h]*(y[h].Sign>0?r.Lower!.Value:r.Upper!.Value);}
                }
                for(int b=0;b<locals.Count;b++)
                {
                    Q? best=null;var opts=locals[b].Options;
                    for(int j=0;j<opts.Count;j++){Tick();Q z=Reduced(opts[j],y);if(best is null||z<best){best=z;selected[b]=j;}}
                    val+=best!.Value;
                }
                return (val,selected);
            }
            Q Violation(Q[] activity)
            {
                Q v=0;for(int h=0;h<d;h++){Tick();var r=m.Rows[master[h]];var a=activity[h];if(r.Lower is {} l&&a<l)v+=l-a;else if(r.Upper is {} u&&a>u)v+=a-u;}return v;
            }
            Q[]? primal=null;Q? primalCost=null;
            void Repair(int[] seed)
            {
                var selection=(int[])seed.Clone();var activity=new Q[d];
                for(int b=0;b<locals.Count;b++)for(int h=0;h<d;h++){Tick();activity[h]+=locals[b].Options[selection[b]].Activity[h];}
                Q current=Violation(activity);
                for(int b=0;b<locals.Count&&current>0;b++)
                {
                    var local=locals[b];var old=local.Options[selection[b]];int chosen=-1;Q? bestRate=null;Q bestGain=0;
                    for(int j=0;j<local.Options.Count;j++)
                    {
                        Tick();var o=local.Options[j];var next=new Q[d];
                        for(int h=0;h<d;h++){Tick();next[h]=activity[h]-old.Activity[h]+o.Activity[h];}
                        Q gain=current-Violation(next);if(gain<=0)continue;
                        Q rate=(o.Cost-old.Cost)/gain;
                        if(bestRate is null||rate<bestRate||rate==bestRate&&gain>bestGain){bestRate=rate;bestGain=gain;chosen=j;}
                    }
                    if(chosen<0)continue;selection[b]=chosen;repairs++;
                    for(int h=0;h<d;h++){Tick();activity[h]+=local.Options[chosen].Activity[h]-old.Activity[h];}current-=bestGain;
                }
                if(current!=0)return;
                var x=new Q[values.Length];for(int b=0;b<locals.Count;b++){var local=locals[b];var option=local.Options[selection[b]];for(int j=0;j<local.Columns.Length;j++){Tick();x[local.Columns[j]]=option.Values[j];}}
                var receipt=ExactLinear.Check(m,x,null);
                if(receipt.Status==Verdict.VerifiedFeasible&&receipt.Objective is {} z&&(primalCost is null||sense*z<sense*primalCost)){primal=x;primalCost=z;}
            }
            var y=new Q[d];var best=Evaluate(y);Q zero=best.Bound;Repair(best.Selected);
            for(int sweep=0;sweep<MaxSweeps;sweep++)
            {
                sweeps++;bool improved=false;
                for(int h=0;h<d;h++)
                {
                    var row=m.Rows[master[h]];var candidates=new SortedSet<Q>{0,y[h]};bool cap=false;
                    foreach(var local in locals)
                    {
                        var opts=local.Options;
                        for(int i=0;i<opts.Count&&!cap;i++)for(int j=i+1;j<opts.Count;j++)
                        {
                            Tick();Q delta=opts[j].Activity[h]-opts[i].Activity[h];if(delta==0)continue;
                            Q candidate=(Reduced(opts[j],y,h)-Reduced(opts[i],y,h))/delta;
                            if(candidate.Sign>0&&row.Lower is null||candidate.Sign<0&&row.Upper is null)continue;
                            if(!candidates.Contains(candidate)&&candidates.Count>=MaxCandidates){cap=true;truncated=true;break;}
                            candidates.Add(candidate);
                        }
                        if(cap)break;
                    }
                    Q original=y[h],chosen=original;
                    foreach(var candidate in candidates)
                    {
                        if(candidate==original)continue;y[h]=candidate;var ev=Evaluate(y);
                        if(ev.Bound>best.Bound){best=ev;chosen=candidate;improved=true;}
                    }
                    y[h]=chosen;
                    if(chosen!=original)Repair(best.Selected);
                }
                if(!improved)break;
            }
            Repair(best.Selected);
            var full=new Q[m.Rows.Length];for(int h=0;h<d;h++)full[master[h]]=y[h];
            var certificate=new SearchCertificate(p,full,primal);var verified=SearchProof.Verify(m,certificate,ct);
            if(verified is null||verified.Bound!=sense*best.Bound)return null;
            return new(certificate,verified,sense*zero,evaluations,sweeps,repairs,truncated,work);
        }
        catch(Limit){return null;}catch(OverflowException){return null;}
    }
}
