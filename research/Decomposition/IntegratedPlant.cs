using WowDi.Research.Sparse;

namespace WowDi.Research.Decomposition;

/// <summary>Multi-department plant model (procurement, raw inventory, production with setups and overtime, finished goods,
/// distribution with truck capacity, lost sales). All variables are integer. Departments are coupled through shared
/// material, machine hours and transport capacity: an integrated plan must satisfy every shared constraint at once.
/// Scenarios inject disruptions (machine breakdown, demand spike, supplier outage) into the same data.
/// The siloed baseline mimics sequential departmental planning; both plans are scored on the SAME model and verified
/// exactly by SparseVerifier, so the comparison measures only decision quality.</summary>
public sealed class IntegratedPlant
{
    public int P,T,Mat,V,C;
    public long[,] Bom=null!;                 // [p,m] material units per product unit
    public long[,,] Dem=null!;                // [p,c,t]
    public long[] UnitCost=null!,SetupCost=null!,HoldFg=null!,Penalty=null!,Hours=null!,SetupHours=null!;
    public long[] HoldRaw=null!,InitRaw=null!;
    public long[,] Price=null!,SupCap0=null!; // [v,m]
    public long[,,] SupCap=null!;             // [v,m,t]
    public long[] RegHours=null!,TruckCap=null!;public long OtHours,OtCost,OtMax,XMax;
    public long[] Transport=null!;            // per customer per unit
    public string Scenario="base";

    public static IntegratedPlant Generate(int products,int periods,int materials,int suppliers,int customers,int seed,string scenario)
    {
        var r=new Random(seed);var g=new IntegratedPlant{P=products,T=periods,Mat=materials,V=suppliers,C=customers,Scenario=scenario};
        g.Bom=new long[products,materials];g.Dem=new long[products,customers,periods];
        g.UnitCost=new long[products];g.SetupCost=new long[products];g.HoldFg=new long[products];g.Penalty=new long[products];
        g.Hours=new long[products];g.SetupHours=new long[products];
        for(int p=0;p<products;p++)
        {
            for(int m=0;m<materials;m++)g.Bom[p,m]=r.Next(3)==0?0:r.Next(1,4);
            if(Enumerable.Range(0,materials).All(m=>g.Bom[p,m]==0))g.Bom[p,r.Next(materials)]=1;
            g.UnitCost[p]=r.Next(2,8);g.SetupCost[p]=r.Next(50,200);g.HoldFg[p]=r.Next(1,3);g.Penalty[p]=r.Next(60,120);
            g.Hours[p]=r.Next(1,4);g.SetupHours[p]=r.Next(5,20);
            for(int c=0;c<customers;c++)for(int t=0;t<periods;t++)g.Dem[p,c,t]=r.Next(3)==0?0:r.Next(1,15);
        }
        g.HoldRaw=new long[materials];g.InitRaw=new long[materials];
        for(int m=0;m<materials;m++){g.HoldRaw[m]=1;g.InitRaw[m]=r.Next(50,150);}
        g.Price=new long[suppliers,materials];g.SupCap0=new long[suppliers,materials];g.SupCap=new long[suppliers,materials,periods];
        for(int v=0;v<suppliers;v++)for(int m=0;m<materials;m++){g.Price[v,m]=r.Next(2,10);g.SupCap0[v,m]=r.Next(100,400);}
        for(int v=0;v<suppliers;v++)for(int m=0;m<materials;m++)for(int t=0;t<periods;t++)g.SupCap[v,m,t]=g.SupCap0[v,m];
        g.Transport=Enumerable.Range(0,customers).Select(_=>(long)r.Next(1,6)).ToArray();
        long avgLoad=0;for(int p=0;p<products;p++){long d=0;for(int c=0;c<customers;c++)for(int t=0;t<periods;t++)d+=g.Dem[p,c,t];avgLoad+=g.Hours[p]*d/periods+g.SetupHours[p];}
        g.RegHours=Enumerable.Repeat(avgLoad*9/10,periods).ToArray();   // regular capacity slightly below average load
        g.OtHours=Math.Max(1,avgLoad/10);g.OtCost=g.OtHours*2;g.OtMax=3;g.XMax=100_000;
        long avgUnits=0;for(int p=0;p<products;p++)for(int c=0;c<customers;c++)for(int t=0;t<periods;t++)avgUnits+=g.Dem[p,c,t];
        g.TruckCap=Enumerable.Repeat(avgUnits/periods*11/10,periods).ToArray();
        // disruptions
        if(scenario=="breakdown")for(int t=periods/3;t<periods/3+2&&t<periods;t++)g.RegHours[t]=g.RegHours[t]*3/10;
        if(scenario=="spike")for(int t=periods/2;t<periods/2+2&&t<periods;t++)for(int p=0;p<products;p++)for(int c=0;c<customers;c++)g.Dem[p,c,t]=g.Dem[p,c,t]*14/10;
        if(scenario=="supplier")
        {   // the cheapest supplier of every material is unavailable for three periods
            for(int m=0;m<materials;m++){int best=Enumerable.Range(0,suppliers).OrderBy(v=>g.Price[v,m]).First();for(int t=1;t<Math.Min(periods,4);t++)g.SupCap[best,m,t]=0;}
        }
        return g;
    }

    // ---- column layout
    int Nx=>P*T; int Ny=>P*T; int Nf=>P*T; int Nr=>Mat*T; int Nb=>V*Mat*T; int No=>T; int Nz=>P*C*T;
    public int X(int p,int t)=>p*T+t;
    public int Y(int p,int t)=>Nx+p*T+t;
    public int F(int p,int t)=>Nx+Ny+p*T+t;
    public int Rw(int m,int t)=>Nx+Ny+Nf+m*T+t;
    public int B(int v,int m,int t)=>Nx+Ny+Nf+Nr+(v*Mat+m)*T+t;
    public int O(int t)=>Nx+Ny+Nf+Nr+Nb+t;
    public int Z(int p,int c,int t)=>Nx+Ny+Nf+Nr+Nb+No+(p*C+c)*T+t;
    public int U(int p,int c,int t)=>Nx+Ny+Nf+Nr+Nb+No+Nz+(p*C+c)*T+t;
    public int Columns=>Nx+Ny+Nf+Nr+Nb+No+2*Nz;

    public SparseModel BuildModel()
    {
        var b=new SparseBuilder($"plant-{Scenario}-p{P}-t{T}",false);
        for(int p=0;p<P;p++)for(int t=0;t<T;t++)b.AddColumn(0,XMax,true,UnitCost[p]);
        for(int p=0;p<P;p++)for(int t=0;t<T;t++)b.AddColumn(0,1,true,SetupCost[p]);
        for(int p=0;p<P;p++)for(int t=0;t<T;t++)b.AddColumn(0,null,true,HoldFg[p]);
        for(int m=0;m<Mat;m++)for(int t=0;t<T;t++)b.AddColumn(0,null,true,HoldRaw[m]);
        for(int v=0;v<V;v++)for(int m=0;m<Mat;m++)for(int t=0;t<T;t++)b.AddColumn(0,SupCap[v,m,t],true,Price[v,m]);
        for(int t=0;t<T;t++)b.AddColumn(0,OtMax,true,OtCost);
        for(int p=0;p<P;p++)for(int c=0;c<C;c++)for(int t=0;t<T;t++)b.AddColumn(0,null,true,Transport[c]);
        for(int p=0;p<P;p++)for(int c=0;c<C;c++)for(int t=0;t<T;t++)b.AddColumn(0,null,true,Penalty[p]);
        var cols=new List<int>();var vals=new List<long>();
        void Row(Q? lo,Q? hi){b.AddRow(cols.ToArray(),vals.ToArray(),lo,hi);cols.Clear();vals.Clear();}
        void Add(int col,long v){cols.Add(col);vals.Add(v);}
        for(int p=0;p<P;p++)for(int t=0;t<T;t++)
        {   // finished goods balance: f_{t-1} + x_t - Σ_c z_t - f_t = 0
            if(t>0)Add(F(p,t-1),1);Add(X(p,t),1);for(int c=0;c<C;c++)Add(Z(p,c,t),-1);Add(F(p,t),-1);Row(0,0);
            Add(X(p,t),1);Add(Y(p,t),-XMax);Row(null,0);                                       // setup linking
            for(int c=0;c<C;c++){Add(Z(p,c,t),1);Add(U(p,c,t),1);Row(Dem[p,c,t],Dem[p,c,t]);} // demand served or lost
        }
        for(int m=0;m<Mat;m++)for(int t=0;t<T;t++)
        {   // raw balance with one-period lead time: r_{t-1} + Σ_v b_{t-1} - Σ_p bom x_t - r_t = -init (t=0)
            if(t>0){Add(Rw(m,t-1),1);for(int v=0;v<V;v++)Add(B(v,m,t-1),1);}
            for(int p=0;p<P;p++)if(Bom[p,m]>0)Add(X(p,t),-Bom[p,m]);
            Add(Rw(m,t),-1);
            long rhs=t==0?-InitRaw[m]:0;Row(rhs,rhs);
        }
        for(int t=0;t<T;t++)
        {   // machine hours (production + HR overtime decision)
            for(int p=0;p<P;p++){Add(X(p,t),Hours[p]);Add(Y(p,t),SetupHours[p]);}Add(O(t),-OtHours);Row(null,RegHours[t]);
            for(int p=0;p<P;p++)for(int c=0;c<C;c++)Add(Z(p,c,t),1);Row(null,TruckCap[t]);        // transport capacity
        }
        return b.Build();
    }

    /// <summary>Sequential departmental plan: production first (regular hours only, lot-for-lot, highest penalty first),
    /// procurement buys exactly what that plan needs one period ahead from the cheapest available supplier (production
    /// shrinks when material is missing), distribution ships cheapest-customer-first within truck capacity.</summary>
    public long[] Siloed()
    {
        var v=new long[Columns];
        var raw=new long[Mat];for(int m=0;m<Mat;m++)raw[m]=InitRaw[m];
        var fg=new long[P];
        var order=Enumerable.Range(0,P).OrderByDescending(p=>Penalty[p]).ToArray();
        for(int t=0;t<T;t++)
        {
            // procurement for next period is decided after production of this period (below)
            long hours=RegHours[t];
            foreach(var p in order)
            {
                long need=0;for(int c=0;c<C;c++)need+=Dem[p,c,t];
                need=Math.Max(0,need-fg[p]);
                if(need==0)continue;
                long byHours=(hours-SetupHours[p])/Hours[p];if(byHours<=0)continue;
                long byMat=long.MaxValue;for(int m=0;m<Mat;m++)if(Bom[p,m]>0)byMat=Math.Min(byMat,raw[m]/Bom[p,m]);
                long q=Math.Min(need,Math.Min(byHours,byMat));if(q<=0)continue;
                v[X(p,t)]=q;v[Y(p,t)]=1;hours-=SetupHours[p]+Hours[p]*q;fg[p]+=q;
                for(int m=0;m<Mat;m++)raw[m]-=Bom[p,m]*q;
            }
            // distribution: cheapest customers first, within truck capacity
            long truck=TruckCap[t];
            foreach(var c in Enumerable.Range(0,C).OrderBy(c=>Transport[c]))for(int p=0;p<P;p++)
            {long q=Math.Min(Dem[p,c,t],Math.Min(fg[p],truck));v[Z(p,c,t)]=q;fg[p]-=q;truck-=q;v[U(p,c,t)]=Dem[p,c,t]-q;}
            for(int p=0;p<P;p++)v[F(p,t)]=fg[p];
            for(int m=0;m<Mat;m++)v[Rw(m,t)]=raw[m];          // end-of-period raw stock, before this period's orders arrive
            // procurement for period t+1 production (lot-for-lot forecast of next period's demand)
            if(t+1<T)for(int m=0;m<Mat;m++)
            {
                long need=0;for(int p=0;p<P;p++){long d=0;for(int c=0;c<C;c++)d+=Dem[p,c,t+1];need+=Bom[p,m]*d;}
                need=Math.Max(0,need-raw[m]);
                foreach(var s in Enumerable.Range(0,V).OrderBy(s=>Price[s,m])){long q=Math.Min(need,SupCap[s,m,t]);v[B(s,m,t)]=q;need-=q;raw[m]+=q;}
            }
        }
        return v;
    }

    /// <summary>Cost by department and service level of an assignment (reporting only; the verifier scores the objective).</summary>
    public Dictionary<string,double> Breakdown(long[] v)
    {
        double proc=0,prod=0,inv=0,dist=0,lost=0,served=0,demand=0;
        for(int vv=0;vv<V;vv++)for(int m=0;m<Mat;m++)for(int t=0;t<T;t++)proc+=Price[vv,m]*v[B(vv,m,t)];
        for(int p=0;p<P;p++)for(int t=0;t<T;t++){prod+=UnitCost[p]*v[X(p,t)]+SetupCost[p]*v[Y(p,t)];inv+=HoldFg[p]*v[F(p,t)];}
        for(int t=0;t<T;t++)prod+=OtCost*v[O(t)];
        for(int m=0;m<Mat;m++)for(int t=0;t<T;t++)inv+=HoldRaw[m]*v[Rw(m,t)];
        for(int p=0;p<P;p++)for(int c=0;c<C;c++)for(int t=0;t<T;t++){dist+=Transport[c]*v[Z(p,c,t)];lost+=Penalty[p]*v[U(p,c,t)];served+=v[Z(p,c,t)];demand+=Dem[p,c,t];}
        return new(){["procurement"]=proc,["production"]=prod,["inventory"]=inv,["distribution"]=dist,["lostSales"]=lost,["serviceLevel"]=Math.Round(served/Math.Max(1,demand),4)};
    }
}
