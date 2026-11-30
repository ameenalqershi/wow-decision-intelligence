using System.Numerics;
using IndustrialGeneralMath;
using WowDi.Research.Sparse;
using AdvancedResearch.Span;
namespace AdvancedResearch.FractionFree;
internal sealed record BareissResult(SpanPlan Plan,int Blocks,int Skipped,long Updates,long ExactDivisions,long PeakStoredBits,long PeakIntermediateBits,int PeakBlockEntries);
internal static class BareissProducer
{
    internal const int MaxBlockRows=128,MaxBlockColumns=128,MaxBlockEntries=32768,MaxStoredBits=4096,MaxIntermediateBits=8192;
    private sealed class Limit:Exception {}
    private sealed record Row(int Original,SortedDictionary<int,BigInteger> Entries);
    internal static BareissResult Discover(LinearModel m,CancellationToken ct)
    {
        var reductions=new List<Combination>();int blocks=0,skipped=0,peakEntries=0;long updates=0,divisions=0,stored=0,intermediate=0,proofTerms=0;
        BareissResult Finish(Combination? conflict=null)
        {
            var p=new SpanPlan(reductions.ToArray(),conflict);
            if(!SpanProof.Verify(m,p,ct))p=new([]);
            return new(p,blocks,skipped,updates,divisions,stored,intermediate,peakEntries);
        }
        if(!SpanProof.Admitted(m,ct))return new(new([]),0,0,0,0,0,0,0);
        int n=m.Rows.Length, rhs=m.Variables.Length, provenance=rhs+1;
        var parents=Enumerable.Range(0,n).ToArray();var sizes=Enumerable.Repeat(1,n).ToArray();var first=new Dictionary<int,int>();
        int Root(int i){while(parents[i]!=i){parents[i]=parents[parents[i]];i=parents[i];}return i;}
        void Union(int i,int j){i=Root(i);j=Root(j);if(i==j)return;if(sizes[i]<sizes[j])(i,j)=(j,i);parents[j]=i;sizes[i]+=sizes[j];}
        for(int i=0;i<n;i++)
        {
            ct.ThrowIfCancellationRequested();if(!SpanProof.Equality(m.Rows[i]))continue;
            foreach(var (j,_) in m.Rows[i].Terms){ct.ThrowIfCancellationRequested();if(first.TryGetValue(j,out int r))Union(i,r);else first.Add(j,i);}
        }
        var groups=new Dictionary<int,List<int>>();
        for(int i=0;i<n;i++)
        {
            ct.ThrowIfCancellationRequested();if(!SpanProof.Equality(m.Rows[i]))continue;
            int root=Root(i);if(!groups.TryGetValue(root,out var group))groups.Add(root,group=[]);group.Add(i);
        }
        void Tick(){ct.ThrowIfCancellationRequested();if(++updates>SpanProof.MaxWork)throw new Limit();}
        BigInteger Stored(BigInteger x)
        {
            long bits=BigInteger.Abs(x).GetBitLength();stored=Math.Max(stored,bits);if(bits>MaxStoredBits)throw new Limit();return x;
        }
        BigInteger Intermediate(BigInteger x)
        {
            long bits=BigInteger.Abs(x).GetBitLength();intermediate=Math.Max(intermediate,bits);if(bits>MaxIntermediateBits)throw new Limit();return x;
        }
        foreach(var group in groups.Values)
        {
            ct.ThrowIfCancellationRequested();blocks++;
            if(updates>=SpanProof.MaxWork)return Finish();
            if(group.Count>MaxBlockRows){skipped++;continue;}
            var columns=new HashSet<int>();foreach(int i in group)foreach(var (j,_) in m.Rows[i].Terms){ct.ThrowIfCancellationRequested();columns.Add(j);}
            if(columns.Count>MaxBlockColumns){skipped++;continue;}
            // A failed block never commits its unverified partial witnesses.
            var local=new List<Combination>();
            try
            {
                var active=new List<Row>();int entries=0;
                foreach(int i in group)
                {
                    var r=m.Rows[i];BigInteger scale=1;
                    void Denominator(Q q){Tick();scale=Stored(Intermediate(scale/BigInteger.GreatestCommonDivisor(scale,q.D)*q.D));}
                    Denominator(r.Lower!.Value);
                    foreach(var (_,a) in r.Terms)Denominator(a);
                    var values=new SortedDictionary<int,BigInteger>();
                    foreach(var (j,a) in r.Terms){Tick();values.Add(j,Stored(Intermediate(a.N*(scale/a.D))));}
                    var b=r.Lower.Value;if(b.Sign!=0)values.Add(rhs,Stored(Intermediate(b.N*(scale/b.D))));
                    values.Add(provenance+i,scale);entries+=values.Count;
                    peakEntries=Math.Max(peakEntries,entries);if(entries>MaxBlockEntries)throw new Limit();
                    active.Add(new(i,values));
                }
                BigInteger previous=1;
                while(true)
                {
                    ct.ThrowIfCancellationRequested();
                    int pivotIndex=-1,pivotColumn=int.MaxValue;long bits=long.MaxValue;
                    for(int i=0;i<active.Count;i++)
                    {
                        Tick();var f=active[i].Entries.First();if(f.Key>=rhs)continue;
                        long b=BigInteger.Abs(f.Value).GetBitLength();
                        if(f.Key<pivotColumn||f.Key==pivotColumn&&b<bits){pivotIndex=i;pivotColumn=f.Key;bits=b;}
                    }
                    if(pivotIndex<0)break;
                    var pivot=active[pivotIndex];active.RemoveAt(pivotIndex);
                    var p=pivot.Entries[pivotColumn];
                    // Include zero-factor rows: they still require scaling p/previous.
                    for(int i=0;i<active.Count;i++)
                    {
                        var row=active[i];var a=row.Entries.GetValueOrDefault(pivotColumn);
                        var keys=a.IsZero?row.Entries.Keys.AsEnumerable():row.Entries.Keys.Concat(pivot.Entries.Keys).Distinct();
                        var next=new SortedDictionary<int,BigInteger>();
                        foreach(int j in keys)
                        {
                            if(j==pivotColumn)continue;Tick();
                            var left=Intermediate(p*row.Entries.GetValueOrDefault(j));
                            var right=Intermediate(a*pivot.Entries.GetValueOrDefault(j));
                            var numerator=Intermediate(left-right);
                            var value=BigInteger.DivRem(numerator,previous,out var rem);divisions++;
                            if(!rem.IsZero)throw new Limit();
                            if(!value.IsZero)next.Add(j,Stored(value));
                            if(entries-row.Entries.Count+next.Count>MaxBlockEntries)throw new Limit();
                        }
                        entries+=next.Count-row.Entries.Count;peakEntries=Math.Max(peakEntries,entries);
                        active[i]=row with{Entries=next};
                    }
                    // pivot storage no longer needed, provenance remains in active rows.
                    entries-=pivot.Entries.Count;previous=p;
                }
                Combination? conflict=null;
                foreach(var row in active)
                {
                    Tick();var own=row.Entries[provenance+row.Original];
                    if(own.IsZero)throw new Limit();
                    var terms=new List<(int,Q)>();
                    foreach(var (j,w) in row.Entries)
                    {
                        Tick();if(j<provenance||j==provenance+row.Original)continue;
                        terms.Add((j-provenance,Q.Of(-w,own)));
                    }
                    var witness=new Combination(row.Original,terms.ToArray());
                    if(terms.Count>SpanProof.MaxWitness)throw new Limit();
                    if(!row.Entries.GetValueOrDefault(rhs).IsZero){conflict=witness;break;}
                    local.Add(witness);
                }
                long extra=local.Sum(w=>(long)w.Terms.Length)+(conflict?.Terms.Length??0);
                if(proofTerms+extra>SpanProof.MaxFill)return Finish();
                reductions.AddRange(local);proofTerms+=extra;
                if(conflict is not null)return Finish(conflict);
            }
            catch(Limit){skipped++;}
            catch(OverflowException){skipped++;}
        }
        return Finish();
    }
}
