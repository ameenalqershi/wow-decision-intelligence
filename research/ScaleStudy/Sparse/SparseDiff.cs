namespace WowDi.Research.Sparse;

/// <summary>Change detection between two versions of a model with the same column/row layout, and incremental exact
/// re-verification of a previously verified assignment. Soundness: if x satisfied every row and column of the old model
/// exactly, and a row (column) is identical in the new model (same coefficients on the same columns, same bounds; same
/// bounds/integrality), then x still satisfies it. Only changed rows/columns need checking; the objective is recomputed
/// in full (it is O(n) and cheap). Values are compared as exact rationals, never by pool index.</summary>
public static class SparseDiff
{
    public sealed record Changes(bool SameLayout,int[] Rows,int[] Columns,bool ObjectiveChanged);

    public static Changes Diff(SparseModel a,SparseModel b)
    {
        if(a.Columns!=b.Columns||a.Rows!=b.Rows||a.Maximize!=b.Maximize)return new(false,[],[],true);
        static bool Same(SparseModel ma,int ia,SparseModel mb,int ib)=>ia<0&&ib<0||ia>=0&&ib>=0&&ma.Pool[ia]==mb.Pool[ib];
        var cols=new List<int>();bool obj=!Same(a,a.ObjectiveOffset,b,b.ObjectiveOffset);
        for(int j=0;j<a.Columns;j++)
        {
            if(!Same(a,a.ColLower[j],b,b.ColLower[j])||!Same(a,a.ColUpper[j],b,b.ColUpper[j])||a.Integer[j]!=b.Integer[j])cols.Add(j);
            if(!Same(a,a.Objective[j],b,b.Objective[j]))obj=true;
        }
        var rows=new List<int>();
        for(int i=0;i<a.Rows;i++)
        {
            int sa=a.RowStart[i],ea=a.RowStart[i+1],sb=b.RowStart[i],eb=b.RowStart[i+1];
            bool same=ea-sa==eb-sb&&Same(a,a.RowLower[i],b,b.RowLower[i])&&Same(a,a.RowUpper[i],b,b.RowUpper[i]);
            for(int k=0;same&&k<ea-sa;k++)same=a.ColIndex[sa+k]==b.ColIndex[sb+k]&&a.Pool[a.ValueIndex[sa+k]]==b.Pool[b.ValueIndex[sb+k]];
            if(!same)rows.Add(i);
        }
        return new(true,rows.ToArray(),cols.ToArray(),obj);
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
