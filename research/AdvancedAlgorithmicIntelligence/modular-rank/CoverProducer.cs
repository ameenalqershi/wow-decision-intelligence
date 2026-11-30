namespace AdvancedResearch.Rank;
internal static class CoverProducer
{
    // Two linear-work heuristics; not maximum matching. Candidate is verified independently.
    internal static SupportCover? Discover(SparseMatrix a,int upper,CancellationToken ct)
    {
        var degrees=new int[a.Columns];
        foreach(var row in a.Rows)foreach(var (j,_) in row){ct.ThrowIfCancellationRequested();degrees[j]++;}
        var chosenCols=Enumerable.Range(0,a.Columns).Where(j=>degrees[j]>1).ToArray();
        var chosenRows=new List<int>();
        for(int i=0;i<a.Rows.Length;i++)
        {
            ct.ThrowIfCancellationRequested();
            if(a.Rows[i].Any(t=>degrees[t.Column]<=1))chosenRows.Add(i);
        }
        var rowFirst=new List<int>();var colSet=new HashSet<int>();
        for(int i=0;i<a.Rows.Length;i++)
        {
            ct.ThrowIfCancellationRequested();
            if(a.Rows[i].Length>1)rowFirst.Add(i);
            else if(a.Rows[i].Length==1)colSet.Add(a.Rows[i][0].Column);
        }
        int first=chosenRows.Count+chosenCols.Length,second=rowFirst.Count+colSet.Count;
        if(Math.Min(first,second)>=upper)return null;
        return first<=second?new(chosenRows.ToArray(),chosenCols):new(rowFirst.ToArray(),colSet.Order().ToArray());
    }
}
