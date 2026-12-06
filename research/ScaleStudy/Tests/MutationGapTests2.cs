using WowDi.Research.Certificates;
using WowDi.Research.Sparse;
using Xunit;

namespace WowDi.Research.ScaleStudy.Tests;

/// <summary>Phase-5 survivor analysis. Each test targets a surviving mutant whose effect is a WRONG DECISION (accepting an
/// infeasible point, an invalid bound) or a lost proof (bound no longer tight), not a message or a counter.
/// The value pool interns in insertion order (lower, upper, cost), which lets a test put a chosen value at index 0.</summary>
public sealed class MutationGapTests2
{
    [Fact]
    public void DoubleAssignmentsAreNeverTruncatedIntoTheIntegerFastPath()
    {
        // x0 + x1 <= 1 with x in [0,1] continuous: (0.75, 0.5) violates it. A fast path taken because SOME value is
        // integral would truncate 0.75 -> 0 and accept the point.
        var b=new SparseBuilder("trunc",false);b.AddColumn(0,1,false,1);b.AddColumn(0,1,false,1);b.AddRow([0,1],[Q.One,Q.One],null,1);
        var m=b.Build();
        var c=SparseVerifier.Check(m,[0.75,0.5]);
        Assert.False(c.ExactFeasible);Assert.Equal(Q.Of(1,4),c.MaxRowViolation);
        Assert.False(SparseVerifier.Check(m,[0.5,1.0]).ExactFeasible);                       // one integral value, one not
        SparseCheck? nanCheck=null;var ex=Record.Exception(()=>nanCheck=SparseVerifier.Check(m,[double.NaN,0.0]));
        Assert.True(ex is ArgumentException||nanCheck is {ExactFeasible:false},"NaN must be rejected, never cast");
        Assert.Throws<ArgumentException>(()=>SparseVerifier.Check(m,[0.5]));                  // length is checked for doubles too
        Assert.Throws<ArgumentException>(()=>SparseVerifier.Check(m,[0.0,0.0,0.0]));
        Assert.True(SparseVerifier.Check(m,[0.5,0.5]).ExactFeasible);
    }

    [Fact]
    public void FirstViolationIndexSurvivesAViolationAtIndexZero()
    {
        var b=new SparseBuilder("first",false);b.AddColumn(0,10,true,1);
        for(int i=0;i<5;i++)b.AddRow([0],[Q.One],null,i==0||i==3?1:9);
        var c=SparseVerifier.Check(b.Build(),[5L],1);
        Assert.Equal(0,c.FirstViolatedRow);Assert.Equal(2,c.ViolatedRows);Assert.Equal(Q.Of(4),c.MaxRowViolation);
        var cb=new SparseBuilder("firstcol",false);for(int j=0;j<4;j++)cb.AddColumn(0,1,true,0);
        var cc=SparseVerifier.Check(cb.Build(),[3L,0,0,2],1);
        Assert.Equal(0,cc.FirstViolatedColumn);Assert.Equal(2,cc.ViolatedColumns);
        var rb=new SparseBuilder("rational",false);rb.AddColumn(0,10,false,1);for(int i=0;i<3;i++)rb.AddRow([0],[Q.One],null,1);
        var exact=SparseVerifier.Check(rb.Build(),[Q.Of(1,2)],1);       // rational value: no row may use the Int128 fast path
        Assert.Equal(0,(int)exact.FastPathRows);Assert.True(exact.ExactFeasible);
        Assert.False(SparseVerifier.Check(b.Build(),[Q.Of(1,2)],1).ExactFeasible);   // integer column at 1/2
    }

    [Fact]
    public void FractionalOffsetOrCostAtPoolIndexZeroBlocksIntegerRounding()
    {
        // offset interned first (pool index 0): min x + 1/3, x integer in [0,5], 2x >= 1 -> LP bound 1/2 + 1/3 = 5/6.
        // Rounding up to 1 would be invalid only if the objective were integral; with a 1/3 offset it is not.
        var b=new SparseBuilder("off0",false);b.SetObjectiveOffset(Q.Of(1,3));b.AddColumn(0,5,true,1);b.AddRow([0],[Q.Of(2)],1,null);
        var m=b.Build();Assert.Equal(0,m.ObjectiveOffset);
        var c=SparseBuilderBound(m,[Q.Of(1,2)]);Assert.False(c.IntegerRounded);Assert.Equal(Q.Of(5,6),c.Bound);
        // fractional cost interned first: column with lower=null, upper=null, cost 1/2 -> cost at index 0
        var b2=new SparseBuilder("cost0",false);b2.AddColumn(null,null,true,Q.Of(1,2));b2.AddRow([0],[Q.One],1,3);
        var m2=b2.Build();Assert.Equal(0,m2.Objective[0]);
        var c2=SafeBound.Compute(m2,[Q.Of(1,2)]);Assert.False(c2.IntegerRounded);Assert.Equal(Q.Of(1,2),c2.Bound);
        // one column WITHOUT objective must not make the whole objective integral (All, not Any)
        var b3=new SparseBuilder("mixed",false);b3.AddColumn(0,5,true,0);b3.AddColumn(Q.Of(1,2),5,false,1);
        var m3=b3.Build();
        var c3=SafeBound.Compute(m3,Array.Empty<Q>());Assert.False(c3.IntegerRounded);Assert.Equal(Q.Of(1,2),c3.Bound);
    }
    private static BoundCertificate SparseBuilderBound(SparseModel m,Q[] y)=>SafeBound.Compute(m,y);

    [Fact]
    public void CleanedRecoversTheExactRationalMultiplierAndToleratesNonFiniteDuals()
    {
        // min x0 + x1 s.t. 10 x0 + 10 x1 >= 3 (x >= 0): exact dual y = 1/10, bound 3/10. The double 0.1 is not 1/10;
        // only the rounded candidates (continued fraction / dyadic) give the exact, tight bound 3/10 = optimum.
        var b=new SparseBuilder("tenth",false);b.AddColumn(0,null,false,1);b.AddColumn(0,null,false,1);b.AddRow([0,1],[Q.Of(10),Q.Of(10)],3,null);
        var m=b.Build();
        var raw=SafeBound.Compute(m,[Q.FromDouble(0.1)]);
        var clean=SafeBound.Cleaned(m,[0.1]);
        Assert.Equal(Q.Of(3,10),clean.Bound);Assert.True(raw.Bound is null||raw.Bound<=clean.Bound);
        Assert.Equal(CertifiedStatus.ProvenOptimal,SafeBound.Assess(m,Q.Of(3,10),clean).Status);
        var nan=SafeBound.Cleaned(m,[double.NaN]);Assert.NotNull(nan.Bound);Assert.True(nan.Bound<=Q.Of(3,10));   // NaN treated as 0, not thrown
        var inf=SafeBound.Compute(m,[double.PositiveInfinity]);Assert.NotNull(inf.Bound);
        // 1/3 needs the continued-fraction candidate (no dyadic equals it)
        var b2=new SparseBuilder("third",false);b2.AddColumn(0,null,false,1);b2.AddRow([0],[Q.Of(3)],1,null);
        Assert.Equal(Q.Of(1,3),SafeBound.Cleaned(b2.Build(),[1.0/3]).Bound);
        // negative multipliers (<= rows) are rounded symmetrically
        var b3=new SparseBuilder("neg",true);b3.AddColumn(0,null,false,1);b3.AddRow([0],[Q.Of(3)],null,1);
        Assert.Equal(Q.Of(1,3),SafeBound.Cleaned(b3.Build(),[-1.0/3]).Bound);
    }

    [Fact]
    public void FreeColumnFallsBackToImpliedBoxWhenTheDeclaredBoxFails()
    {
        // x free, y in [0,4]; row x - y in [0, 2] implies x in [0, 6]; min x with multiplier 0 needs the implied box.
        var b=new SparseBuilder("implied",false);b.AddColumn(null,null,false,1);b.AddColumn(0,4,false,0);b.AddRow([0,1],[Q.One,-Q.One],0,2);
        var m=b.Build();
        Assert.Null(SafeBound.Compute(m,[Q.Zero]).Bound);                    // declared box: x unbounded below
        var c=SafeBound.Cleaned(m,[0.0]);
        Assert.NotNull(c.Bound);Assert.Contains("implied",c.Method);Assert.True(c.Bound<=Q.Zero);
        Assert.Equal(Q.Zero,SafeBound.Cleaned(m,[1.0]).Bound);               // y=1 on the >= side proves x >= 0 exactly
    }
}
