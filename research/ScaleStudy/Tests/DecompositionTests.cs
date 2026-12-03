using WowDi.Research.Decomposition;
using WowDi.Research.Sparse;
using Xunit;
using Xunit.Abstractions;

namespace WowDi.Research.ScaleStudy.Tests;

public sealed class DecompositionTests(ITestOutputHelper output)
{
    /// <summary>Brute-force optimum of tiny CLST instances over ALL integer production vectors (not only zero-inventory plans).</summary>
    private static long BruteForce(LotSizingData m)
    {
        long best=long.MaxValue;int P=m.P,T=m.T;
        var total=new long[P];for(int p=0;p<P;p++)for(int t=0;t<T;t++)total[p]+=m.D[p,t];
        var x=new long[P,T];
        void Rec(int cell)
        {
            if(cell==P*T)
            {
                long cost=0;
                for(int p=0;p<P;p++){long inv=0;for(int t=0;t<T;t++){inv+=x[p,t]-m.D[p,t];if(inv<0)return;cost+=m.Unit[p,t]*x[p,t]+m.Hold[p,t]*inv+(x[p,t]>0?m.Setup[p,t]:0);}if(inv!=0&&false)return;}
                for(int k=0;k<m.R;k++)for(int t=0;t<T;t++){long use=0;for(int p=0;p<P;p++)if(x[p,t]>0)use+=m.A[p,k]*x[p,t]+m.B[p,k];if(use>m.Cap[k,t])return;}
                best=Math.Min(best,cost);return;
            }
            int pp=cell/T,tt=cell%T;
            for(long v=0;v<=total[pp];v++){x[pp,tt]=v;Rec(cell+1);}
        }
        Rec(0);return best;
    }

    private static LotSizingData Tiny(Random r,int P,int T)
    {
        var d=new long[P,T];var a=new long[P,1];var b=new long[P,1];var u=new long[P,T];var h=new long[P,T];var s=new long[P,T];
        for(int p=0;p<P;p++){a[p,0]=r.Next(1,3);b[p,0]=r.Next(0,3);for(int t=0;t<T;t++){d[p,t]=r.Next(0,3);u[p,t]=r.Next(1,4);h[p,t]=r.Next(1,3);s[p,t]=r.Next(1,8);}}
        var cap=new long[1,T];
        for(int t=0;t<T;t++){long use=0;for(int p=0;p<P;p++)use+=a[p,0]*d[p,t]+(d[p,t]>0?b[p,0]:0);cap[0,t]=use+r.Next(0,4);}
        return new LotSizingData{P=P,T=T,R=1,D=d,Unit=u,Hold=h,Setup=s,A=a,B=b,Cap=cap};
    }

    [Fact]
    public void CertifiedBoundNeverExceedsTheBruteForceOptimumAndPlansAreFeasible()
    {
        var r=new Random(41);int cases=0,tight=0;
        for(int c=0;c<400;c++)
        {
            var m=Tiny(r,r.Next(1,3),r.Next(2,4));
            var opt=BruteForce(m);
            var res=LagrangianLotSizing.Run(m,60,1);
            Assert.True(res.CertificateValid);
            var lb=long.Parse(res.CertifiedBound,System.Globalization.CultureInfo.InvariantCulture);
            Assert.True(lb<=opt,$"case {c}: bound {lb} > optimum {opt}");
            Assert.True(res.UpperBound>=opt,$"case {c}: plan {res.UpperBound} below optimum {opt}");
            var check=SparseVerifier.Check(m.BuildModel(),m.Assignment(res.BestPlan));
            Assert.True(check.ExactFeasible);Assert.Equal(Q.Of(res.UpperBound),check.Objective);
            cases++;if(lb==opt&&res.UpperBound==opt)tight++;
        }
        output.WriteLine($"cases={cases} provenOptimal(lb==ub==opt)={tight}");
    }

    [Fact]
    public void TamperedPotentialsAreRejected()
    {
        var m=LotSizingData.Generate(3,6,2,7);
        var unit=new long[6];var setup=new long[6];for(int t=0;t<6;t++){unit[t]=m.Unit[0,t];setup[t]=m.Setup[0,t];}
        // build honest potentials with the exact DP used by the solver (via a 0-multiplier run of the checker inputs)
        var pi=new long[7];
        for(int j=1;j<=6;j++){long best=long.MaxValue;for(int i=0;i<j;i++){long q=0;for(int t=i;t<j;t++)q+=m.D[0,t];long c=q==0?0:setup[i]+unit[i]*q;for(int t=i;t<j-1;t++){long rest=0;for(int u=t+1;u<j;u++)rest+=m.D[0,u];c+=m.Hold[0,t]*rest;}best=Math.Min(best,pi[i]+c);}pi[j]=best;}
        Assert.True(LagrangianLotSizing.CheckCertificateScaled(m,0,unit,setup,pi,pi[6],1));
        var low=(long[])pi.Clone();low[6]-=1;Assert.False(LagrangianLotSizing.CheckCertificateScaled(m,0,unit,setup,low,low[6],1)); // not attained
        var high=(long[])pi.Clone();high[3]+=1000;Assert.False(LagrangianLotSizing.CheckCertificateScaled(m,0,unit,setup,high,high[6],1));
        Assert.False(LagrangianLotSizing.CheckCertificateScaled(m,0,unit,setup,pi,pi[6]-1,1));                // claimed value mismatch
        var shifted=(long[])pi.Clone();shifted[0]=5;Assert.False(LagrangianLotSizing.CheckCertificateScaled(m,0,unit,setup,shifted,shifted[6],1));
    }

    [Fact]
    public void LotForLotIsFeasibleAndRepairNeverBreaksCapacity()
    {
        foreach(var seed in new[]{1,2,3})
        {
            var m=LotSizingData.Generate(40,12,2,seed);var model=m.BuildModel();
            var lfl=LagrangianLotSizing.LotForLot(m,out var plan);
            var c=SparseVerifier.Check(model,m.Assignment(plan));
            Assert.True(c.ExactFeasible);Assert.Equal(Q.Of(lfl),c.Objective);
            // a deliberately capacity-violating plan (one lot in period 0 per product) must be repaired to feasibility
            var greedy=new bool[m.P][];for(int p=0;p<m.P;p++){greedy[p]=new bool[m.T];greedy[p][0]=true;}
            var (cost,rep)=LagrangianLotSizing.Repair(m,greedy);
            var rc=SparseVerifier.Check(model,m.Assignment(rep));
            Assert.True(rc.ExactFeasible);Assert.Equal(Q.Of(cost),rc.Objective);
        }
    }
}
