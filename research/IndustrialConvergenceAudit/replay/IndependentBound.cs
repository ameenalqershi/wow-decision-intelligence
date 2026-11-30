using System.Numerics;
using WowDi.Research.Decomposition;

internal static class IndependentBound
{
    // Specialized CLST source only; all coefficients, capacities and costs nonnegative.
    // The recurrence uses accumulated holding prices, not the producer's arc routine.
    internal static BigInteger Recompute(LotSizingData m, long[,] multipliers, long den)
    {
        if(den<=0||m.P<=0||m.T<=0||m.R<=0||
           multipliers.GetLength(0)!=m.R||multipliers.GetLength(1)!=m.T)
            throw new ArgumentException("profile");
        if(multipliers.Cast<long>().Any(x=>x<0)||m.Cap.Cast<long>().Any(x=>x<0)||
           m.D.Cast<long>().Any(x=>x<0)||m.Unit.Cast<long>().Any(x=>x<0)||
           m.Setup.Cast<long>().Any(x=>x<0)||m.Hold.Cast<long>().Any(x=>x<0)||
           m.A.Cast<long>().Any(x=>x<0)||m.B.Cast<long>().Any(x=>x<0))
            throw new ArgumentException("negative CLST data or multiplier");
        BigInteger sum=0;
        for(int p=0;p<m.P;p++)
        {
            var dp=new BigInteger?[m.T+1];dp[0]=0;
            BigInteger demand=0;
            for(int j=0;j<m.T;j++)demand+=m.D[p,j];
            if(demand>=LotSizingData.M)throw new ArgumentException("production cap");
            for(int i=0;i<m.T;i++)
            {
                BigInteger price=(BigInteger)m.Unit[p,i]*den,fixedCost=(BigInteger)m.Setup[p,i]*den;
                for(int k=0;k<m.R;k++)
                {
                    price+=(BigInteger)multipliers[k,i]*m.A[p,k];
                    fixedCost+=(BigInteger)multipliers[k,i]*m.B[p,k];
                }
                BigInteger accrued=0,unitHolding=0,qty=0;
                for(int j=i;j<m.T;j++)
                {
                    BigInteger d=m.D[p,j];
                    accrued+=d*(price+unitHolding); qty+=d;
                    var candidate=dp[i]!.Value+accrued+(qty>0?fixedCost:0);
                    if(dp[j+1] is null||candidate<dp[j+1]!.Value)dp[j+1]=candidate;
                    unitHolding+=(BigInteger)m.Hold[p,j]*den;
                }
            }
            sum+=dp[m.T]!.Value;
        }
        for(int k=0;k<m.R;k++)for(int j=0;j<m.T;j++)sum-=(BigInteger)multipliers[k,j]*m.Cap[k,j];
        return sum;
    }
}
