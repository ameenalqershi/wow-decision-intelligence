using WowDi.Research.Sparse;
namespace AdvancedResearch.Rank;
internal sealed record SparseMatrix(int Columns,(int Column,Q Value)[][] Rows);
internal sealed record SupportCover(int[] Rows,int[] Columns);
internal sealed record RankWitness(int Prime,int[] Rows,int[] Columns,SupportCover? Cover=null);
internal sealed record RankReceipt(int Lower,int Upper,bool Exact);
internal static class Admission
{
    internal const int MaxDimension=100_000,MaxNonzeros=1_000_000,MaxFill=1_000_000;
    internal const long MaxWork=10_000_000;
    internal static bool Prime(int p)=>p is 101 or 103 or 65521 or 1000003;
    internal static int? Upper(SparseMatrix a,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if(a.Columns<0||a.Columns>MaxDimension||a.Rows.Length>MaxDimension)return null;
        var used=new HashSet<int>();int nonempty=0;long total=0;
        foreach(var row in a.Rows)
        {
            ct.ThrowIfCancellationRequested();
            total+=row.Length;if(total>MaxNonzeros)return null;
            if(row.Length>0)nonempty++;
            int prev=-1;
            foreach(var (j,q) in row)
            {
                ct.ThrowIfCancellationRequested();
                if(j<=prev||j>=a.Columns||q.Sign==0)return null;
                prev=j;used.Add(j);
            }
        }
        return Math.Min(nonempty,used.Count);
    }
}
