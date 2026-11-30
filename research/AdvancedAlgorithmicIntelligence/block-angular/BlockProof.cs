using IndustrialGeneralMath;
using AdvancedResearch.Span;
namespace AdvancedResearch.Blocks;

// Each column belongs to exactly one block. Owner -1 denotes master/linking rows,
// including zero-support rows; no row is discarded.
internal sealed record BlockPlan(int[] ColumnOwner,int[] RowOwner,int BlockCount);
internal sealed record BlockReceipt(int Blocks,int LocalRows,int LinkingRows,long LocalNonzeros,long LinkingNonzeros,int LargestBlock);
internal static class BlockProof
{
    internal static BlockReceipt? Verify(LinearModel m,BlockPlan p,CancellationToken ct)
    {
        if(!SpanProof.Admitted(m,ct)||p.ColumnOwner.Length!=m.Variables.Length||p.RowOwner.Length!=m.Rows.Length||
            p.BlockCount<0||p.BlockCount>m.Variables.Length)return null;
        var counts=new int[p.BlockCount];int next=0;
        foreach(int b in p.ColumnOwner)
        {
            ct.ThrowIfCancellationRequested();
            if(b<0||b>=p.BlockCount)return null;
            if(counts[b]==0&&b!=next++)return null;
            counts[b]++;
        }
        if(next!=p.BlockCount)return null;
        int local=0,link=0;long ln=0,bn=0;
        for(int i=0;i<m.Rows.Length;i++)
        {
            ct.ThrowIfCancellationRequested();
            var terms=m.Rows[i].Terms;
            int owner=terms.Length==0?-1:p.ColumnOwner[terms[0].Column];
            foreach(var (j,_) in terms){ct.ThrowIfCancellationRequested();if(p.ColumnOwner[j]!=owner){owner=-1;break;}}
            if(p.RowOwner[i]!=owner)return null;
            if(owner<0){link++;bn+=terms.Length;}else{local++;ln+=terms.Length;}
        }
        return new(p.BlockCount,local,link,ln,bn,counts.Length==0?0:counts.Max());
    }
}
