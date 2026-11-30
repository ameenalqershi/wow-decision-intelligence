using System.Text;
using IndustrialGeneralMath;
using WowDi.Research.Sparse;
namespace AdvancedResearch.Dominance;

internal static class DominanceProducer
{
    private sealed record Normalized(int Id,Q Pivot,Q? Lo,Q? Hi);
    internal static DominanceWitness[] Discover(LinearModel m,CancellationToken ct)
    {
        if(!DominanceProof.Admitted(m,ct))return [];
        var groups=new Dictionary<string,List<Normalized>>(StringComparer.Ordinal);
        long keyChars=0;
        for(int i=0;i<m.Rows.Length;i++)
        {
            ct.ThrowIfCancellationRequested();
            var r=m.Rows[i];if(r.Terms.Length==0)continue;
            try
            {
                var pivot=r.Terms[0].Value;var sb=new StringBuilder();
                foreach(var (j,a) in r.Terms)
                {
                    ct.ThrowIfCancellationRequested();
                    sb.Append(j).Append(':').Append(a/pivot).Append(';');
                    if(sb.Length>65_536)break;
                }
                if(sb.Length>65_536)continue;
                var lo=pivot.Sign>0?r.Lower:r.Upper;var hi=pivot.Sign>0?r.Upper:r.Lower;
                var row=new Normalized(i,pivot,lo is {} l?l/pivot:null,hi is {} u?u/pivot:null);
                var key=sb.ToString();
                if(!groups.TryGetValue(key,out var group))
                {
                    keyChars+=key.Length;if(keyChars>16_000_000)return [];
                    groups.Add(key,group=[]);
                }
                group.Add(row);
            }
            catch(OverflowException){/* preserve this row */}
        }
        var plan=new List<DominanceWitness>();
        foreach(var group in groups.Values)
        {
            ct.ThrowIfCancellationRequested();
            if(group.Count<2)continue;
            Normalized? lo=null,hi=null;
            foreach(var r in group)
            {
                ct.ThrowIfCancellationRequested();
                if(r.Lo is {} l&&(lo is null||l>lo.Lo!.Value))lo=r;
                if(r.Hi is {} u&&(hi is null||u<hi.Hi!.Value))hi=r;
            }
            // If the group contains no finite sides, retain one representative anyway.
            if(lo is null&&hi is null)lo=group[0];
            foreach(var r in group)
            {
                ct.ThrowIfCancellationRequested();
                if(r.Id==lo?.Id||r.Id==hi?.Id)continue;
                try
                {
                    var source=m.Rows[r.Id];
                    var a=r.Pivot.Sign>0?lo:hi;
                    var b=r.Pivot.Sign>0?hi:lo;
                    SideWitness? lower=source.Lower is null?null:new(a!.Id,r.Pivot/a.Pivot);
                    SideWitness? upper=source.Upper is null?null:new(b!.Id,r.Pivot/b.Pivot);
                    plan.Add(new(r.Id,lower,upper));
                }
                catch(OverflowException){/* preserve this row */}
            }
        }
        var ordered=plan.OrderBy(w=>w.Removed).ToArray();
        return DominanceProof.Verify(m,ordered,ct)?ordered:[];
    }
}
