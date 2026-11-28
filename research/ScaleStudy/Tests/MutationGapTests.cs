using System.Numerics;
using WowDi.Research.Certificates;
using WowDi.Research.Sparse;
using Xunit;

namespace WowDi.Research.ScaleStudy.Tests;

/// <summary>Tests written from an analysis of surviving mutants (Stryker): each targets a behaviour whose mutation would be a
/// real defect (invalid bound, wrong arithmetic, wrong parse, wrong cross-block merge), not a coverage metric.</summary>
public sealed class MutationGapTests
{
    [Fact]
    public void RationalDivisionOrderingAndDecimalParsingEdgeCases()
    {
        Assert.Equal(Q.Of(5,6),Q.Of(2,3)/Q.Of(4,5));
        Assert.Equal(Q.Of(-9,4),Q.Of(3,2)/Q.Of(-2,3));
        Assert.Equal(Q.Of(7,1),Q.Of(14)/Q.Of(2));
        var x=Q.Of(2,7);var same=Q.Parse("4/14");   // equal value, separately constructed
        Assert.False(x<same);Assert.False(x>same);Assert.True(x<=same&&x>=same);Assert.False(x!=same);Assert.True(x==same);
        Assert.True(Q.Of(-1,2)<Q.Of(-1,3));Assert.True(Q.Of(5)>Q.Of(9,2));
        Assert.Equal(Q.Of(1,2),Q.Parse(".5"));Assert.Equal(Q.Of(-1,2),Q.Parse("-.5"));Assert.Equal(Q.Of(5),Q.Parse("5."));
        Assert.Equal(Q.Of(25,1000),Q.Parse("2.5e-2"));Assert.Equal(Q.Of(1200),Q.Parse("1.2E3"));Assert.Equal(Q.Of(3),Q.Parse("+3"));
        Assert.Equal(Q.Of(1,2),Q.Abs(Q.Of(-1,2)));Assert.Equal(Q.Of(1,2),Q.Abs(Q.Of(1,2)));
        Assert.Equal(-1,(int)Q.Of(-1,3).Floor());Assert.Equal(0,(int)Q.Of(1,3).Floor());Assert.Equal(1,(int)Q.Of(1,3).Ceiling());
        Assert.Equal(Q.Of(-3,4),Q.FromDouble(-0.75));Assert.Equal(Q.Of(1L<<53),Q.FromDouble(9007199254740992.0));
        var atLimit=Q.Of(BigInteger.One<<(Q.MaxBits-1),BigInteger.One);             // exactly MaxBits bits: allowed
        Assert.Equal(Q.MaxBits,(int)atLimit.N.GetBitLength());
    }

    [Fact]
    public void IntegralRoundingNeverAppliesToAContinuousObjective()
    {
        // min x, x in [1/2, 10] continuous: the optimum is 1/2; rounding the bound up to 1 would make it INVALID.
        var b=new SparseBuilder("cont",false);b.AddColumn(Q.Of(1,2),10,false,1);var m=b.Build();
        var c=SafeBound.Compute(m,Array.Empty<Q>());
        Assert.Equal(Q.Of(1,2),c.Bound);Assert.False(c.IntegerRounded);
        // integer column with fractional cost: objective is not integral either
        var b2=new SparseBuilder("fraccost",false);b2.AddColumn(1,10,true,Q.Of(1,2));var m2=b2.Build();
        Assert.Equal(Q.Of(1,2),SafeBound.Compute(m2,Array.Empty<Q>()).Bound);
        // fractional offset breaks integrality too
        var b3=new SparseBuilder("off",false);b3.AddColumn(1,10,true,1);b3.SetObjectiveOffset(Q.Of(1,3));var m3=b3.Build();
        Assert.Equal(Q.Of(4,3),SafeBound.Compute(m3,Array.Empty<Q>()).Bound);
        // genuinely integral objective: a fractional LP bound is rounded up (minimization) and down (maximization)
        var b4=new SparseBuilder("int",false);b4.AddColumn(0,10,true,2);b4.AddRow([0],[Q.Of(2)],3,null);var m4=b4.Build();   // 2x >= 3 -> x >= 1.5
        var r4=SafeBound.Compute(m4,[Q.One]);Assert.True(r4.IntegerRounded);Assert.Equal(Q.Of(3),r4.Bound);               // LP 3 already integral
        var b5=new SparseBuilder("int2",false);b5.AddColumn(0,10,true,1);b5.AddRow([0],[Q.Of(2)],3,null);var m5=b5.Build();
        Assert.Equal(Q.Of(2),SafeBound.Compute(m5,[Q.Of(1,2)]).Bound);                                                    // 3/2 -> 2
        var b6=new SparseBuilder("int3",true);b6.AddColumn(0,10,true,1);b6.AddRow([0],[Q.Of(2)],null,3);var m6=b6.Build();    // max x, 2x <= 3
        Assert.Equal(Q.Of(1),SafeBound.Compute(m6,[Q.Of(-1,2)]).Bound);                                                    // 3/2 -> 1
    }

    [Fact]
    public void AssessmentIsDirectionAwareAndCountsMultipliers()
    {
        // max x, x <= 3 (row), x in [0,10]: dual y = -1 on the <= row (minimization form) proves 3.
        var b=new SparseBuilder("max",true);b.AddColumn(0,10,false,1);b.AddRow([0],[Q.One],null,3);var m=b.Build();
        var good=SafeBound.Compute(m,[-Q.One]);
        Assert.Equal(Q.Of(3),good.Bound);Assert.Equal(1,good.MultipliersUsed);Assert.Equal(0,good.MultipliersZeroed);
        Assert.Equal(CertifiedStatus.ProvenOptimal,SafeBound.Assess(m,3,good).Status);
        var gap=SafeBound.Assess(m,2,good);Assert.Equal(CertifiedStatus.CertifiedGap,gap.Status);Assert.Equal(Q.One,gap.AbsoluteGap);
        var bad=SafeBound.Assess(m,4,good);Assert.Equal(CertifiedStatus.Contradiction,bad.Status);Assert.Equal(-Q.One,bad.AbsoluteGap);
        var wrongSide=SafeBound.Compute(m,[Q.One]);                    // needs the row's (infinite) lower side -> zeroed
        Assert.Equal(1,wrongSide.MultipliersZeroed);Assert.Equal(0,wrongSide.MultipliersUsed);Assert.Equal(Q.Of(10),wrongSide.Bound);
        Assert.Equal(CertifiedStatus.NoFiniteBound,SafeBound.Assess(m,1,new BoundCertificate(null,false,0,0,0,"x")).Status);
        // min with implied box method label
        var f=new SparseBuilder("free",false);f.AddColumn(0,10,false,1);f.AddColumn(null,null,false,0);
        f.AddRow([0,1],[Q.One,-Q.One],2,null);f.AddRow([1],[Q.One],0,4);var fm=f.Build();
        var cl=SafeBound.Cleaned(fm,[1.0,Math.BitIncrement(1.0)]);
        Assert.NotNull(cl.Bound);Assert.Contains("cleaned",cl.Method);
    }

    [Fact]
    public void ImpliedBoundsCoverBothCoefficientSignsAndBothRowSides()
    {
        // -2x + y <= 4 with y >= 0 -> x >= -2 ; -2x + y >= -6 with y <= 3 -> x <= 9/2 ; integer x rounds inward to 4
        var b=new SparseBuilder("ib2",false);b.AddColumn(null,null,false,0);b.AddColumn(0,3,false,0);b.AddColumn(null,null,true,0);
        b.AddRow([0,1],[Q.Of(-2),Q.One],-6,4);
        b.AddRow([2,1],[Q.Of(-2),Q.One],-6,4);
        var (lo,hi)=SafeBound.ImpliedBounds(b.Build(),1);
        Assert.Equal(Q.Of(-2),lo[0]);Assert.Equal(Q.Of(9,2),hi[0]);
        Assert.Equal(Q.Of(-2),lo[2]);Assert.Equal(Q.Of(4),hi[2]);          // integer: floor(9/2) = 4
        // a second pass is needed when a bound depends on another implied bound
        var c=new SparseBuilder("chain",false);c.AddColumn(0,null,false,0);c.AddColumn(0,null,false,0);c.AddColumn(0,5,false,0);
        c.AddRow([0,1],[Q.One,-Q.One],null,0);   // x0 <= x1
        c.AddRow([1,2],[Q.One,-Q.One],null,0);   // x1 <= x2 <= 5
        var (_,h1)=SafeBound.ImpliedBounds(c.Build(),1);var (_,h2)=SafeBound.ImpliedBounds(c.Build(),2);
        Assert.Equal(Q.Of(5),h1[1]);Assert.Null(h1[0]);Assert.Equal(Q.Of(5),h2[0]);
    }

    [Fact]
    public void VerifierMergesBlocksDeterministicallyAcrossBlockBoundaries()
    {
        // 70,000 rows -> 3 blocks of 32,768. Violations placed in blocks 2 and 3 only.
        var b=new SparseBuilder("blocks",false);int rows=70_000;
        b.AddColumn(0,100,true,1);
        for(int i=0;i<rows;i++)b.AddRow([0],[Q.One],null,i==40_000?4:i==69_999?3:10);
        var m=b.Build();
        foreach(var par in new[]{1,2,4})
        {
            var c=SparseVerifier.Check(m,[5L],par);
            Assert.False(c.ExactFeasible);Assert.Equal(2,c.ViolatedRows);Assert.Equal(40_000,c.FirstViolatedRow);
            Assert.Equal(Q.Of(2),c.MaxRowViolation);Assert.Equal(rows,(int)c.FastPathRows);Assert.Equal(0,c.ViolatedColumns);
            Assert.Equal(-1,c.FirstViolatedColumn);Assert.Equal(Q.Of(5),c.Objective);
        }
        var ok=SparseVerifier.Check(m,[3L],2);Assert.True(ok.ExactFeasible);Assert.Equal(-1,ok.FirstViolatedRow);Assert.Equal(Q.Zero,ok.MaxRowViolation);
        // columns spanning blocks: 40,000 columns, two out of bounds in the second block
        var cb=new SparseBuilder("cols",false);for(int j=0;j<40_000;j++)cb.AddColumn(0,1,true,0);var cm=cb.Build();
        var x=new long[40_000];x[33_000]=2;x[39_999]=-3;
        var cc=SparseVerifier.Check(cm,x,2);
        Assert.Equal(2,cc.ViolatedColumns);Assert.Equal(33_000,cc.FirstViolatedColumn);Assert.Equal(Q.Of(3),cc.MaxColumnViolation);
    }
}
