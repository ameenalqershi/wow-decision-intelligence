using System.Numerics;
using WowDi.Research.Certificates;
using WowDi.Research.Sparse;
using Xunit;

namespace WowDi.Research.ScaleStudy.Tests;

/// <summary>Phase 9 mutation gaps of SafeBound: bounds stored at pool index 0, multi-pass propagation, multiplier
/// bookkeeping, the cleaned candidate set, rounding helpers and the reported method/detail strings.</summary>
public sealed class SafeBoundMutationTests3
{
    static Q I(long v)=>Q.Of(v,BigInteger.One);
    static Q R(long n,long d)=>Q.Of(n,d);

    [Fact]
    public void Bounds_stored_at_pool_index_zero_are_used()
    {
        // column upper bound is the first pooled value (index 0): x1 - x0 <= 3, x0 <= 5  =>  x1 <= 8
        var b=new SparseBuilder("u0",false);b.AddColumn(null,I(5),false,Q.Zero);b.AddColumn(I(0),null,false,Q.Zero);b.AddRow([1,0],[I(1),I(-1)],null,I(3));
        var m=b.Build();Assert.Equal(0,m.ColUpper[0]);
        Assert.Equal(I(8),SafeBound.ImpliedBounds(m).Upper[1]);
        // row lower bound at index 0 (coefficient 1 and bound 1 share it): x >= 1
        b=new SparseBuilder("l0",false);b.AddColumn(null,null,false,Q.Zero);b.AddRow([0],[I(1)],I(1),null);m=b.Build();Assert.Equal(0,m.RowLower[0]);
        Assert.Equal(I(1),SafeBound.ImpliedBounds(m).Lower[0]);
        // negative coefficient, row lower at index 0: -x >= -1  =>  x <= 1
        b=new SparseBuilder("nl0",false);b.AddColumn(null,null,false,Q.Zero);b.AddRow([0],[I(-1)],I(-1),null);m=b.Build();Assert.Equal(0,m.RowLower[0]);
        Assert.Equal(I(1),SafeBound.ImpliedBounds(m).Upper[0]);
        // negative coefficient, row upper at index 0: -x <= -1  =>  x >= 1
        b=new SparseBuilder("nu0",false);b.AddColumn(null,null,false,Q.Zero);b.AddRow([0],[I(-1)],null,I(-1));m=b.Build();Assert.Equal(0,m.RowUpper[0]);
        Assert.Equal(I(1),SafeBound.ImpliedBounds(m).Lower[0]);
    }

    [Fact]
    public void A_lower_bound_found_late_triggers_another_pass()
    {
        // row 0: x0 + x1 <= 10 (x0 >= 0, x1 <= 100); row 1: x1 >= 2. Pass 1 only finds lo(x1) = 2; pass 2 gives x0 <= 8.
        var b=new SparseBuilder("late",false);b.AddColumn(I(0),null,false,Q.Zero);b.AddColumn(null,I(100),false,Q.Zero);
        b.AddRow([0,1],[I(1),I(1)],null,I(10));b.AddRow([1],[I(1)],I(2),null);var m=b.Build();
        var (lo,hi)=SafeBound.ImpliedBounds(m,2);
        Assert.Equal(I(2),lo[1]);Assert.Equal(I(8),hi[0]);
        Assert.Null(SafeBound.ImpliedBounds(m,1).Upper[0]);
    }

    static SparseModel MinXAtLeast3(bool lowerZero)
    {
        var b=new SparseBuilder("m",false);b.AddColumn(lowerZero?I(0):null,null,false,I(1));b.AddRow([0],[I(1)],I(3),null);return b.Build();
    }

    [Fact]
    public void Multiplier_bookkeeping_and_methods_are_reported_exactly()
    {
        // two rows; a zero multiplier is neither used nor zeroed; a multiplier whose bound is infinite is zeroed
        var b=new SparseBuilder("k",false);b.AddColumn(I(0),I(9),false,I(1));b.AddRow([0],[I(1)],I(3),null);b.AddRow([0],[I(1)],I(1),null);var m=b.Build();
        var c=SafeBound.Compute(m,[I(1),Q.Zero]);
        Assert.Equal((1,0),(c.MultipliersUsed,c.MultipliersZeroed));Assert.Equal(I(3),c.Bound);Assert.Equal("box-lagrangian/exact",c.Method);
        var z=SafeBound.Compute(m,[I(-1),Q.Zero]);Assert.Equal((0,1),(z.MultipliersUsed,z.MultipliersZeroed));
        // unbounded reduced cost: no bound, column reported, never claimed integer-rounded
        var u=SafeBound.Compute(MinXAtLeast3(false),[Q.Zero]);
        Assert.Equal(new BoundCertificate(null,false,0,0,0,"box-lagrangian/exact"),u);
        // the implied box is named in the method
        var mm=MinXAtLeast3(false);var withBox=SafeBound.Compute(mm,[Q.Zero],SafeBound.ImpliedBounds(mm));
        Assert.Equal(I(3),withBox.Bound);Assert.Equal("box-lagrangian/exact+implied-bounds",withBox.Method);
        Assert.Equal("box-lagrangian/exact:no-finite-candidate",SafeBound.Best(mm,[Q.Zero]).Method);
    }

    [Fact]
    public void Cleaned_needs_negation_and_both_implied_box_retries()
    {
        // min x0 + x1, x0 + x1 >= 3, both free: only +1 certifies (a solver reporting -1 needs the negated candidate);
        // no implied bounds exist, so the retries cannot rescue it
        var b=new SparseBuilder("neg",false);b.AddColumn(null,null,false,I(1));b.AddColumn(null,null,false,I(1));b.AddRow([0,1],[I(1),I(1)],I(3),null);
        Assert.Equal(I(3),SafeBound.Cleaned(b.Build(),[-1.0]).Bound);
        // declared box fails, the implied box (2 passes) certifies
        var one=SafeBound.Cleaned(MinXAtLeast3(false),[0.0]);Assert.Equal(I(3),one.Bound);Assert.Equal("box-lagrangian/exact+implied-bounds+cleaned",one.Method);
        // a chain needing three passes: x0 >= x1, x1 >= x2, x2 >= 5 (rows in that order), min x0
        var c=new SparseBuilder("chain",false);for(int j=0;j<3;j++)c.AddColumn(null,null,false,j==0?I(1):Q.Zero);
        c.AddRow([0,1],[I(1),I(-1)],Q.Zero,null);c.AddRow([1,2],[I(1),I(-1)],Q.Zero,null);c.AddRow([2],[I(1)],I(5),null);var cm=c.Build();
        Assert.Null(SafeBound.Best(cm,SafeBound.ImpliedBounds(cm,2),[Q.Zero,Q.Zero,Q.Zero]).Bound);
        Assert.Equal(I(5),SafeBound.Cleaned(cm,[0.0,0.0,0.0]).Bound);
        // a found bound is not recomputed over the implied box
        Assert.Equal("box-lagrangian/exact+cleaned",SafeBound.Cleaned(MinXAtLeast3(true),[1.0]).Method);
    }

    [Fact]
    public void Candidate_set_is_complete_and_ordered()
    {
        var all=SafeBound.Candidates([0.3,-0.7]);
        Assert.Equal(18,all.Length);
        var raw=new[]{Q.FromDouble(0.3),Q.FromDouble(-0.7)};
        Assert.Equal(raw,all[0]);
        int[] bits=[0,8,16,24,32];for(int i=0;i<5;i++)Assert.Equal(raw.Select(v=>SafeBound.Dyadic(v,bits[i])),all[1+i]);
        long[] dens=[16,1024,1<<20];for(int i=0;i<3;i++)Assert.Equal(raw.Select(v=>SafeBound.Simple(v,dens[i])),all[6+i]);
        Assert.Equal(R(3,10),all[8][0]);Assert.Equal(R(-7,10),all[8][1]);
        for(int i=0;i<9;i++)Assert.Equal(all[i].Select(v=>-v),all[9+i]);
        Assert.Equal(Q.Zero,SafeBound.Candidates([double.NaN])[0][0]);
    }

    [Fact]
    public void Dyadic_rounds_to_nearest_with_ties_away_from_zero()
    {
        Assert.Equal(R(1,2),SafeBound.Dyadic(R(3,8),2));Assert.Equal(R(-1,2),SafeBound.Dyadic(R(-3,8),2));
        Assert.Equal(R(1,4),SafeBound.Dyadic(R(5,16),2));Assert.Equal(R(-1,4),SafeBound.Dyadic(R(-5,16),2));
        Assert.Equal(R(1,2),SafeBound.Dyadic(R(7,16),2));Assert.Equal(R(-1,2),SafeBound.Dyadic(R(-7,16),2));
        Assert.Equal(Q.Zero,SafeBound.Dyadic(R(1,3),0));Assert.Equal(Q.One,SafeBound.Dyadic(R(2,3),0));Assert.Equal(-Q.One,SafeBound.Dyadic(R(-2,3),0));
        Assert.Equal(R(5,4),SafeBound.Dyadic(R(5,4),8));
    }

    [Fact]
    public void Simple_is_the_continued_fraction_convergent_within_the_denominator_limit()
    {
        var pi=R(314159,100000);
        Assert.Equal(R(22,7),SafeBound.Simple(pi,16));Assert.Equal(R(355,113),SafeBound.Simple(pi,1000));Assert.Equal(I(3),SafeBound.Simple(pi,6));
        Assert.Equal(R(22,7),SafeBound.Simple(pi,7));                       // denominator equal to the limit is allowed
        Assert.Equal(R(-22,7),SafeBound.Simple(-pi,16));Assert.Equal(R(-355,113),SafeBound.Simple(-pi,1000));
        Assert.Equal(I(-4),SafeBound.Simple(R(-7,2),1));                    // floor for negatives
        Assert.Equal(R(-7,2),SafeBound.Simple(R(-7,2),2));
        Assert.Equal(Q.Zero,SafeBound.Simple(pi,0));Assert.Equal(Q.Zero,SafeBound.Simple(Q.Zero,16));
    }

    [Fact]
    public void Assessment_details_name_the_reason()
    {
        var m=MinXAtLeast3(true);
        Assert.Equal("unbounded column 7",SafeBound.Assess(m,I(3),new(null,false,0,0,7,"x")).Detail);
        Assert.Equal("verified incumbent beats a valid bound: model, data or verifier defect",SafeBound.Assess(m,I(2),new(I(3),false,1,0,null,"x")).Detail);
        Assert.Equal("meth+integer-rounding",SafeBound.Assess(m,I(4),new(I(3),true,1,0,null,"meth")).Detail);
        Assert.Equal("meth",SafeBound.Assess(m,I(3),new(I(3),false,1,0,null,"meth")).Detail);
    }
}
