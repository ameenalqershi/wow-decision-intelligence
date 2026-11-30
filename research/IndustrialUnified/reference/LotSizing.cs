using WowDi.Research.Sparse;

namespace WowDi.Research.Decomposition;

/// <summary>Capacitated multi-item lot sizing with setup times (CLST). Columns per (p,t), in this order: production x
/// (integer, [0,M]), inventory s (integer, [0,∞)), setup y (binary). Rows: balance s_{t-1}+x_t-s_t = d_t; linking
/// x - M y ≤ 0; capacity per (k,t): Σ_p a_pk x_pt + b_pk y_pt ≤ C_kt. The random stream is identical to the earlier
/// ScaleStudy generator, so models and results are comparable. Lot-for-lot is feasible by construction.</summary>
public sealed class LotSizingData
{
    public const long M=10_000;
    public required int P,T,R;
    public required long[,] D,Unit,Hold,Setup,A,B,Cap;
    public long Demand(int p,int t)=>D[p,t];
    public int X(int p,int t)=>3*(p*T+t);

    public static LotSizingData Generate(int products,int periods,int resources,int seed)
    {
        var r=new Random(seed);
        var d=new long[products,periods];var a=new long[products,resources];var b=new long[products,resources];
        for(int p=0;p<products;p++)
        {
            for(int t=0;t<periods;t++)d[p,t]=r.Next(4)==0?0:r.Next(1,50);
            for(int k=0;k<resources;k++){a[p,k]=r.Next(1,4);b[p,k]=r.Next(1,10);}
        }
        var unit=new long[products,periods];var hold=new long[products,periods];var setup=new long[products,periods];
        for(int p=0;p<products;p++)for(int t=0;t<periods;t++){unit[p,t]=r.Next(1,5);hold[p,t]=r.Next(1,3);setup[p,t]=r.Next(20,80);}
        var cap=new long[resources,periods];
        for(int t=0;t<periods;t++)for(int k=0;k<resources;k++)
        {
            long use=0;for(int p=0;p<products;p++)use+=a[p,k]*d[p,t]+(d[p,t]>0?b[p,k]:0);
            cap[k,t]=use+use/5+10;
        }
        return new(){P=products,T=periods,R=resources,D=d,Unit=unit,Hold=hold,Setup=setup,A=a,B=b,Cap=cap};
    }

    public SparseModel BuildModel()
    {
        var b=new SparseBuilder($"lotsizing-p{P}-t{T}-r{R}",false);
        for(int p=0;p<P;p++)for(int t=0;t<T;t++)
        {b.AddColumn(0,M,true,Unit[p,t]);b.AddColumn(0,null,true,Hold[p,t]);b.AddColumn(0,1,true,Setup[p,t]);}
        for(int p=0;p<P;p++)for(int t=0;t<T;t++)
        {
            if(t==0)b.AddRow([X(p,t),X(p,t)+1],[1L,-1L],D[p,t],D[p,t]);
            else b.AddRow([X(p,t-1)+1,X(p,t),X(p,t)+1],[1L,1L,-1L],D[p,t],D[p,t]);
            b.AddRow([X(p,t),X(p,t)+2],[1L,-M],null,0);
        }
        var cols=new int[2*P];var coef=new long[2*P];
        for(int t=0;t<T;t++)for(int k=0;k<R;k++)
        {
            for(int p=0;p<P;p++){cols[2*p]=X(p,t);coef[2*p]=A[p,k];cols[2*p+1]=X(p,t)+2;coef[2*p+1]=B[p,k];}
            b.AddRow(cols,coef,null,Cap[k,t]);
        }
        return b.Build();
    }

    /// <summary>Column vector (x,s,y per (p,t)) for a production plan given as lot start flags: lot[p,t]=true means a lot is
    /// produced in t covering demand from t up to the next lot start (zero-inventory-ordering plan).</summary>
    public long[] Assignment(bool[,] lot)
    {
        var v=new long[3*P*T];
        for(int p=0;p<P;p++)
        {
            int t=0;
            while(t<T)
            {
                int j=t+1;while(j<T&&!lot[p,j])j++;
                long qty=0;for(int u=t;u<j;u++)qty+=D[p,u];
                if(lot[p,t]&&qty>0){v[X(p,t)]=qty;v[X(p,t)+2]=1;}
                else if(!lot[p,t]&&t==0&&qty>0)throw new InvalidOperationException("period 0 demand without a lot");
                long inv=qty;
                for(int u=t;u<j;u++){inv-=D[p,u];v[X(p,u)+1]=inv;}
                t=j;
            }
        }
        return v;
    }
}
