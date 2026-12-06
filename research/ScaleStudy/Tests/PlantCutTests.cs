using WowDi.Research.Decomposition;
using Xunit;

namespace WowDi.Research.ScaleStudy.Tests;

public sealed class PlantCutTests
{
    /// <summary>Exhaustive: every integer point of the relaxation that the (l,S) proof uses (finished-goods balance with
    /// f_-1 = 0, 0 &lt;= z_t &lt;= dem_t, 0 &lt;= x_t &lt;= M y_t, y binary, f &gt;= 0) satisfies EVERY (l,S) inequality for every
    /// subset S. Any integer-feasible plant plan lies in this relaxation, so the cuts never remove a feasible plan.</summary>
    [Fact]
    public void LSInequalitiesHoldForEveryIntegerPointOfTheRelaxationWithOrWithoutOpeningStock()
    {
        var r=new Random(5);int checkedPoints=0;
        for(int inst=0;inst<40;inst++)
        {
            int T=r.Next(1,4),M=r.Next(1,6);var dem=Enumerable.Range(0,T).Select(_=>r.Next(0,4)).ToArray();
            long D(int t,int l){long s=0;for(int k=t;k<=l;k++)s+=dem[k];return s;}
            var x=new int[T];var z=new int[T];var y=new int[T];
            long s0=inst%2==0?0:r.Next(0,4);   // opening finished-goods stock (rolling horizon)
            void Rec(int t,long stock)
            {
                if(t==T)
                {
                    checkedPoints++;
                    // recompute f_l
                    var f=new long[T];long st=s0;for(int k=0;k<T;k++){st+=x[k]-z[k];f[k]=st;}
                    for(int l=0;l<T;l++)for(int mask=1;mask<(1<<(l+1));mask++)
                    {
                        long lhs=0,rhs=f[l];
                        for(int k=0;k<=l;k++)if((mask>>k&1)==1){lhs+=x[k];rhs+=D(k,l)*y[k];}
                        Assert.True(lhs<=rhs,$"cut violated T={T} l={l} S={mask}");
                    }
                    return;
                }
                for(int yy=0;yy<=1;yy++)for(int xx=0;xx<=M*yy;xx++)for(int zz=0;zz<=dem[t];zz++)
                {
                    long ns=stock+xx-zz;if(ns<0)continue;
                    x[t]=xx;y[t]=yy;z[t]=zz;Rec(t+1,ns);
                }
            }
            Rec(0,s0);
        }
        Assert.True(checkedPoints>1000);
    }

    [Fact]
    public void SeparatedCutsAreSatisfiedByBaselinePlansAndCutTheFractionalPoint()
    {
        foreach(var sc in new[]{"base","multi-breakdown","raw-shortage","budget-cut"})
        {
            var g=PlantV2.Generate(8,6,3,sc,true);
            var plans=new[]{g.Baseline("siloed"),g.Baseline("mrp")};
            // a fractional point with tiny setups: x = demand, y = x / XMax (what the weak LP does)
            var frac=new double[g.Columns];
            for(int p=0;p<g.P;p++)for(int t=0;t<g.T;t++){long d=0;for(int c=0;c<g.C;c++)d+=g.Dem[p,c,t];frac[g.X(p,t)]=d;frac[g.Y(p,t)]=d/(double)g.XMax;}
            var cuts=PlantCuts.Separate(g,frac);
            Assert.NotEmpty(cuts);g.Cuts.AddRange(cuts);
            foreach(var plan in plans)Assert.Equal(0,PlantCuts.Violations(g,plan));
            // every separated cut is violated by the point it was separated from
            foreach(var (cols,vals,up) in cuts){double s=0;for(int k=0;k<cols.Length;k++)s+=vals[k]*frac[cols[k]];Assert.True(s>up);}
        }
    }
}
