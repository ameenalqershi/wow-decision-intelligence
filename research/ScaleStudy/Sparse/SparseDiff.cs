namespace WowDi.Research.Sparse;

/// <summary>Change detection between two versions of a model with the same column/row layout, and incremental exact
/// re-verification of a previously verified assignment. Soundness: if x satisfied every row and column of the old model
/// exactly, and a row (column) is identical in the new model (same coefficients on the same columns, same bounds; same
/// bounds/integrality), then x still satisfies it. Only changed rows/columns need checking; the objective is recomputed
/// in full (it is O(n) and cheap). Values are compared as exact rationals, never by pool index.</summary>
public static class SparseDiff
{
    public sealed record Changes(bool SameLayout,int[] Rows,int[] Columns,bool ObjectiveChanged);

    /// <summary>Phase 7: values are first mapped from a's pool to b's pool once (exact rational equality, O(pool)); every
    /// per-entry comparison is then an integer comparison. Sound for any pools: equal mapped indices imply equal values;
    /// a value absent from b maps to -2 and always counts as changed. Rows are scanned in parallel blocks.</summary>
    public static Changes Diff(SparseModel a,SparseModel b,int parallelism=1)
    {
        if(a.Columns!=b.Columns||a.Rows!=b.Rows||a.Maximize!=b.Maximize)return new(false,[],[],true);
        var index=new Dictionary<Q,int>(b.Pool.Length);for(int i=0;i<b.Pool.Length;i++)index.TryAdd(b.Pool[i],i);
        var map=new int[a.Pool.Length];for(int i=0;i<map.Length;i++)map[i]=index.TryGetValue(a.Pool[i],out var k)?k:-2;
        bool Same(int ia,int ib)=>ia<0?ib<0:ib>=0&&(map[ia]==ib||a.Pool[ia]==b.Pool[ib]);   // fallback compare: duplicate values in b's pool
        var cols=new List<int>();bool obj=!Same(a.ObjectiveOffset,b.ObjectiveOffset);
        for(int j=0;j<a.Columns;j++)
        {
            if(!Same(a.ColLower[j],b.ColLower[j])||!Same(a.ColUpper[j],b.ColUpper[j])||a.Integer[j]!=b.Integer[j])cols.Add(j);
            if(!Same(a.Objective[j],b.Objective[j]))obj=true;
        }
        const int Block=1<<14;int blocks=(a.Rows+Block-1)/Block;var found=new List<int>[blocks];
        Parallel.For(0,blocks,new ParallelOptions{MaxDegreeOfParallelism=Math.Max(1,parallelism)},blk=>
        {
            var l=new List<int>();int end=Math.Min(a.Rows,(blk+1)*Block);
            for(int i=blk*Block;i<end;i++)
            {
                int sa=a.RowStart[i],ea=a.RowStart[i+1],sb=b.RowStart[i],eb=b.RowStart[i+1];
                bool same=ea-sa==eb-sb&&Same(a.RowLower[i],b.RowLower[i])&&Same(a.RowUpper[i],b.RowUpper[i]);
                for(int k=0;same&&k<ea-sa;k++){int va=a.ValueIndex[sa+k],vb=b.ValueIndex[sb+k];same=a.ColIndex[sa+k]==b.ColIndex[sb+k]&&(map[va]==vb||a.Pool[va]==b.Pool[vb]);}
                if(!same)l.Add(i);
            }
            found[blk]=l;
        });
        return new(true,found.SelectMany(l=>l).ToArray(),cols.ToArray(),obj);
    }

    public sealed record Incremental(bool ExactFeasible,Q Objective,int CheckedRows,int CheckedColumns,int ViolatedRows,int ViolatedColumns,bool UsedFullCheck);

    /// <summary>Re-verify x on the new model. previousFullyFeasible must come from an exact check of x on the old model;
    /// if it is false or the layout differs, a full exact check is performed instead.</summary>
    public static Incremental Recheck(SparseModel newModel,long[] x,bool previousFullyFeasible,Changes changes,int parallelism=1)
    {
        if(!previousFullyFeasible||!changes.SameLayout||x.Length!=newModel.Columns)
        {
            var full=SparseVerifier.Check(newModel,x,parallelism);
            return new(full.ExactFeasible,full.Objective,newModel.Rows,newModel.Columns,full.ViolatedRows,full.ViolatedColumns,true);
        }
        int badR=0,badC=0;
        foreach(var j in changes.Columns)
        {
            var v=Q.Of(x[j]);
            if(newModel.ColLower[j]>=0&&v<newModel.Pool[newModel.ColLower[j]]||newModel.ColUpper[j]>=0&&v>newModel.Pool[newModel.ColUpper[j]])badC++;
        }
        foreach(var i in changes.Rows)
        {
            var act=Q.Zero;for(int k=newModel.RowStart[i];k<newModel.RowStart[i+1];k++)act+=newModel.Pool[newModel.ValueIndex[k]]*Q.Of(x[newModel.ColIndex[k]]);
            if(newModel.RowLower[i]>=0&&act<newModel.Pool[newModel.RowLower[i]]||newModel.RowUpper[i]>=0&&act>newModel.Pool[newModel.RowUpper[i]])badR++;
        }
        var objv=newModel.ObjectiveOffset>=0?newModel.Pool[newModel.ObjectiveOffset]:Q.Zero;
        for(int j=0;j<newModel.Columns;j++)if(newModel.Objective[j]>=0&&x[j]!=0)objv+=newModel.Pool[newModel.Objective[j]]*Q.Of(x[j]);
        return new(badR==0&&badC==0,objv,changes.Rows.Length,changes.Columns.Length,badR,badC,false);
    }
}
