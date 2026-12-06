using WowDi.Research.Sparse;
using Xunit;

namespace WowDi.Research.ScaleStudy.Tests;

public sealed class SparseDiffTests
{
    private static SparseModel Make(Random r,int n,int m,Func<int,int,long>? tweakCoef=null,Func<int,(long?,long?)>? tweakRow=null,Func<int,(long?,long?)>? tweakCol=null,long offset=0)
    {
        var b=new SparseBuilder("d",false);if(offset!=0)b.SetObjectiveOffset(Q.Of(offset));
        var rr=new Random(r.Next());
        for(int j=0;j<n;j++){var (lo,hi)=tweakCol?.Invoke(j)??(0,10);b.AddColumn(lo is {} l?Q.Of(l):null,hi is {} h?Q.Of(h):null,true,rr.Next(1,5));}
        for(int i=0;i<m;i++)
        {
            var cols=Enumerable.Range(0,n).Where(_=>rr.Next(3)==0).ToArray();if(cols.Length==0)cols=[rr.Next(n)];
            var coefs=cols.Select(j=>tweakCoef?.Invoke(i,j)??rr.Next(1,4)).Select(c=>c==0?1:c).Select(c=>Q.Of(c)).ToArray();
            var (lo,hi)=tweakRow?.Invoke(i)??(null,(long?)(rr.Next(5,40)));
            b.AddRow(cols,coefs,lo is {} l2?Q.Of(l2):null,hi is {} h2?Q.Of(h2):null);
        }
        return b.Build();
    }

    [Fact]
    public void IncrementalRecheckAgreesWithAFullCheckOnRandomChanges()
    {
        int compared=0,incremental=0;
        for(int s=0;s<3000;s++)
        {
            var r=new Random(s);int n=r.Next(1,12),m=r.Next(1,10);
            var seedA=r.Next();var a=Make(new Random(seedA),n,m);
            var x=Enumerable.Range(0,n).Select(_=>(long)r.Next(0,6)).ToArray();
            var ca=SparseVerifier.Check(a,x);
            // B: same generator, then a random kind of change (row bound, coefficient, column bound, objective offset, none)
            int kind=r.Next(5),target=r.Next(Math.Max(n,m)),delta=r.Next(-6,7);
            SparseModel b=kind switch
            {
                0=>Make(new Random(seedA),n,m,tweakRow:i=>i==target%m?(null,(long?)Math.Max(0,20+delta)):(null,null)),
                1=>Make(new Random(seedA),n,m,tweakCoef:(i,j)=>i==target%m&&j==target%n?Math.Max(1,2+delta):0),
                2=>Make(new Random(seedA),n,m,tweakCol:j=>j==target%n?(0,(long?)Math.Max(0,3+delta)):(0,10)),
                3=>Make(new Random(seedA),n,m,offset:delta),
                _=>Make(new Random(seedA),n,m),
            };
            // tweakRow returning (null,null) for untouched rows must reproduce the generator's own bounds: rebuild A the same way
            var a2=kind==0?Make(new Random(seedA),n,m,tweakRow:_=>(null,null)):a;
            if(kind==0){a=a2;ca=SparseVerifier.Check(a,x);}
            var diff=SparseDiff.Diff(a,b);var inc=SparseDiff.Recheck(b,x,ca.ExactFeasible,diff);var full=SparseVerifier.Check(b,x);
            Assert.Equal(full.ExactFeasible,inc.ExactFeasible);Assert.Equal(full.Objective,inc.Objective);
            compared++;if(!inc.UsedFullCheck)incremental++;
            if(kind==4)Assert.Empty(diff.Rows);
        }
        Assert.Equal(3000,compared);Assert.True(incremental>500,$"incremental path used {incremental} times");
    }

    [Fact]
    public void PoolMappedParallelDiffEqualsANaiveExactComparison()
    {
        // naive reference: compare every entry as exact rationals (the phase-6 definition), on random changed models
        static int[] Naive(SparseModel a,SparseModel b)=>Enumerable.Range(0,a.Rows).Where(i=>
        {
            int sa=a.RowStart[i],ea=a.RowStart[i+1],sb=b.RowStart[i],eb=b.RowStart[i+1];
            bool B(int x,int y)=>x<0?y<0:y>=0&&a.Pool[x]==b.Pool[y];
            if(ea-sa!=eb-sb||!B(a.RowLower[i],b.RowLower[i])||!B(a.RowUpper[i],b.RowUpper[i]))return true;
            for(int k=0;k<ea-sa;k++)if(a.ColIndex[sa+k]!=b.ColIndex[sb+k]||a.Pool[a.ValueIndex[sa+k]]!=b.Pool[b.ValueIndex[sb+k]])return true;
            return false;
        }).ToArray();
        for(int s=0;s<1500;s++)
        {
            var r=new Random(s);int n=r.Next(1,14),m=r.Next(1,40);var seed=r.Next();int target=r.Next(m),tj=r.Next(n),delta=r.Next(-5,6);
            var a=Make(new Random(seed),n,m,tweakRow:_=>(null,null));
            // coefficients introduce values absent from a's pool (delta far away) or present in it; pools differ in order
            var b=Make(new Random(seed),n,m,tweakCoef:(i,j)=>i==target&&j==tj?Math.Max(1,2+delta*7):0,tweakRow:i=>i==(target*3+1)%m&&delta>0?(null,(long?)(13+delta)):(null,null));
            var want=Naive(a,b);
            Assert.Equal(want,SparseDiff.Diff(a,b).Rows);
            Assert.Equal(want,SparseDiff.Diff(a,b,4).Rows);
        }
    }

    [Fact]
    public void DifferentLayoutFallsBackToAFullCheck()
    {
        var r=new Random(1);var a=Make(r,4,3);var b=Make(new Random(2),5,3);
        var d=SparseDiff.Diff(a,b);Assert.False(d.SameLayout);
        Assert.True(SparseDiff.Recheck(b,[0,0,0,0,0],true,d).UsedFullCheck);
    }
}
