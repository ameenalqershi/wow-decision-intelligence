using WowDi.Research.Sparse;

namespace WowDi.Research.Decomposition;

/// <summary>Phase-5 plant model: v1 (procurement, raw stock with lead time, production with setups and overtime, finished
/// goods, transport capacity, lost sales) plus energy (time-of-use price, peak-power cap), preventive maintenance
/// (one maintenance per window, consuming machine hours), revenue (profit objective) and optional per-department budgets
/// (procurement, distribution, overtime) as hard policy constraints. All data integral; every plan is scored and verified
/// exactly on the SAME model. Objective: minimise cost - revenue (= maximise profit).</summary>
public sealed class PlantV2
{
    public int P,T,Mat,V,C;
    public long[,] Bom=null!;public long[,,] Dem=null!;
    public long[] UnitCost=null!,SetupCost=null!,HoldFg=null!,Goodwill=null!,Hours=null!,SetupHours=null!,Revenue=null!,Kwh=null!;
    public long[] HoldRaw=null!,InitRaw=null!;public long[,] Price=null!;public long[,,] SupCap=null!,PriceT=null!;
    public long[] RegHours=null!,TruckCap=null!,EPrice=null!,ECap=null!;public long OtHours,OtCost,OtMax,XMax;
    public long[] Transport=null!;
    public int MaintWindow;public long MaintHours,MaintCost;
    public long? BudProc,BudDist,BudHr;
    public string Scenario="base";
    /// <summary>Columns fixed to executed values (rolling-horizon replanning: the past cannot change).</summary>
    public Dictionary<int,long>? Fixed;
    /// <summary>Valid inequalities appended after the model rows (e.g. separated (l,S) cuts): (columns, coefficients, upper).</summary>
    public List<(int[] Cols,long[] Vals,long Upper)> Cuts=[];
    /// <summary>Opening finished-goods stock per product (rolling horizon); null = 0.</summary>
    public long[]? InitFg;
    // ---- phase-7 rolling-horizon options (all off by default: the model is unchanged unless set)
    /// <summary>Terminal value credited per unit of finished goods / raw material left at the end of the window
    /// (counters the end-of-horizon effect: a window must not treat leftover stock as worthless).</summary>
    public long[]? TerminalFg,TerminalRaw;
    /// <summary>Liquidity: cash available above the reserve at the start of the window. When set, for every period t the
    /// cumulative cash out-flow (purchases, production, setups, overtime, transport, maintenance) minus the cumulative
    /// in-flow (revenue, received <see cref="ReceivableDelay"/> periods after delivery) up to t must not exceed it.</summary>
    public long? CashHeadroom;public int ReceivableDelay=1;
    /// <summary>Cash part of the holding costs (storage actually paid); null = HoldFg/HoldRaw. Capital-cost surcharges
    /// added to the holding costs for planning are not cash and are excluded here.</summary>
    public long[]? CashHoldFg,CashHoldRaw;
    // ---- phase-8 finance (with CashHeadroom): supplier terms, scheduled flows, credit line
    /// <summary>Purchases are paid this many periods after the order (supplier payment terms).</summary>
    public int PayDelay=0;
    /// <summary>Net scheduled cash out-flow per period not decided by the plan: payroll and fixed expenses, loan
    /// repayments and other commitments, existing payables, minus scheduled collections (may be negative).</summary>
    public long[]? ScheduledNetOut;
    /// <summary>Phase 9, intra-period timing: when true, every out-flow of a period is paid BEFORE any in-flow of that period
    /// arrives (collections of period t only count from period t+1 on), so the balance must stay at or above the reserve
    /// after the out-flows; ScheduledIn (collections) must then be given separately. False = netting at period end.</summary>
    public bool InflowsAfterOutflows;public long[]? ScheduledIn;
    int Late=>InflowsAfterOutflows?1:0;
    /// <summary>Credit line: outstanding balance L_t (0..CreditLimit) at the end of each period; interest CreditRateBp/10000
    /// per period on L_t, paid in the next period (and charged in the objective).</summary>
    public long CreditLimit=0;public long CreditRateBp=0;
    public bool HasCredit=>CashHeadroom is not null&&CreditLimit>0;
    // ---- phase-8 management objectives (weights in currency per unit, chosen by management) and hard limits
    public long WInventory,WEnergy,WLost,WOvertime;
    // ---- phase-8 sector constraints
    /// <summary>Shelf life per product in periods (null/0 = unlimited): FIFO perishability, stock at the end of t can only
    /// consist of the production of the last L periods (plus fresh opening stock while t &lt; L).</summary>
    public int[]? ShelfLife;
    /// <summary>Batch size per product (null/1 = any quantity): production only in whole batches (x = B·n, n integer).</summary>
    public long[]? BatchSize;
    bool HasBatches=>BatchSize is not null&&BatchSize.Any(b=>b>1);
    public int N(int p,int t)=>Columns+Dev+(HasCredit?T:0)+p*T+t;
    /// <summary>Minimum-shortfall mode (phase 8): every cash row gets a slack (cash missing below the reserve) charged at this
    /// penalty per currency unit, so the model always has a plan: the one that needs the least extra funding. Such a plan is
    /// NOT executable without a management decision; it only quantifies the shortfall and how to minimise it.</summary>
    public long? CashSlackPenalty;
    bool HasSlack=>CashHeadroom is not null&&CashSlackPenalty is not null;
    public int SlackCol(int t)=>Columns+Dev+(HasCredit?T:0)+(HasBatches?P*T:0)+t;
    public long? MaxInventory,MaxEnergy,MaxLost,MaxOvertime;
    int Dev=>2*(ChangePenalties?.Count??0);
    public int L(int t)=>Columns+Dev+t;
    /// <summary>Plan stability: (column, previously planned value, penalty per unit of change). Each adds two non-negative
    /// deviation columns after the base columns and one row x - d+ + d- = target.</summary>
    public List<(int Col,long Target,long Weight)>? ChangePenalties;
    /// <summary>Base columns plus stability deviation columns.</summary>
    public int TotalColumns=>Columns+Dev+(HasCredit?T:0)+(HasBatches?P*T:0)+(HasSlack?T:0);
    /// <summary>Extends a base plan with the deviation columns implied by it (for verification on the stabilised model).</summary>
    public long[] WithDeviations(long[] basePlan)
    {
        if(TotalColumns==Columns)return basePlan;
        var v=new long[TotalColumns];Array.Copy(basePlan,v,Columns);
        if(ChangePenalties is {Count:>0} cp)
            for(int i=0;i<cp.Count;i++){var d=basePlan[cp[i].Col]-cp[i].Target;v[Columns+2*i]=Math.Max(0,d);v[Columns+2*i+1]=Math.Max(0,-d);}
        if(HasBatches)for(int p=0;p<P;p++)for(int t=0;t<T;t++){var bs=Math.Max(1,BatchSize![p]);v[N(p,t)]=basePlan[X(p,t)]/bs;}   // exactness checked by the row x = B·n
        if(HasSlack&&!HasCredit)for(int t=0;t<T;t++)v[SlackCol(t)]=Math.Max(0,CashOutUpTo(basePlan,t)-CashHeadroom!.Value);
        if(HasCredit)
        {   // the smallest borrowing that keeps every cumulative cash row satisfied (forward: interest depends on earlier balances)
            Int128 interest=0;
            for(int t=0;t<T;t++)
            {
                if(t>0)interest+=(Int128)CreditRateBp*v[L(t-1)];
                Int128 need=10000*(Int128)(CashOutUpTo(basePlan,t)-CashHeadroom!.Value)+interest;   // 10000*L_t >= need
                long lt=need<=0?0:(long)((need+9999)/10000);
                if(HasSlack){var take=Math.Min(lt,CreditLimit);v[SlackCol(t)]=lt-take;lt=take;}   // borrow first, the rest is shortfall
                v[L(t)]=lt;   // may exceed CreditLimit: the exact check then rejects the plan
            }
        }
        return v;
    }

    /// <summary>Cumulative plan-dependent cash out-flow minus collected revenue up to period t, plus scheduled net
    /// out-flows (the left side of cash row t without borrowing).</summary>
    public long CashOutUpTo(long[] x,int t)
    {
        long s=0;
        for(int tau=0;tau<=t;tau++)
        {
            for(int p=0;p<P;p++){s+=(UnitCost[p]+Kwh[p]*EPrice[tau])*x[X(p,tau)]+SetupCost[p]*x[Y(p,tau)]+(CashHoldFg??HoldFg)[p]*x[F(p,tau)];
                for(int c=0;c<C;c++)s+=(Transport[c]-(tau+ReceivableDelay+Late<=t?Revenue[p]:0))*x[Z(p,c,tau)];}
            if(tau+PayDelay<=t)for(int v=0;v<V;v++)for(int m=0;m<Mat;m++)s+=PriceT[v,m,tau]*x[B(v,m,tau)];
            for(int m=0;m<Mat;m++)s+=(CashHoldRaw??HoldRaw)[m]*x[Rw(m,tau)];
            s+=OtCost*x[O(tau)]+MaintCost*x[W(tau)]+(ScheduledNetOut?[tau]??0);
        }
        if(InflowsAfterOutflows)s+=ScheduledIn?[t]??0;   // this period's collections are not there yet
        return s;
    }
    /// <summary>Use the big-M implied by the constraints (hours incl. maximum overtime, and peak power) instead of XMax in
    /// the setup link x &lt;= M y. Every integer-feasible point satisfies x &lt;= M (implied), so the feasible set is unchanged
    /// and any bound of the tightened model is a bound of the original.</summary>
    public bool ImpliedBigM=false;   // measured: ~4% of the gap closed, and the safe-bound cleaning lost tightness on multi-breakdown -> off by default
    /// <summary>Phase 8: setup big-M also capped by the remaining demand D(t..T-1) of the product. Not a valid inequality
    /// for every feasible point (over-production is feasible) but valid by DOMINANCE: with non-negative costs, no terminal
    /// value and no change penalties, cutting over-production never increases the objective, so at least one optimal plan
    /// satisfies it and any bound of the restricted model bounds the original. Plans are always verified on the ORIGINAL
    /// model. Ignored (unsafe) when terminal values or change penalties are present.</summary>
    public bool DemandBigM=false;
    /// <summary>Why the demand cap would not be valid by dominance here (null: valid). Dominance needs: removing production never
    /// raises the objective (no terminal value on finished goods, no change penalties — a lower plan could cost a change) and
    /// no production quantity is imposed from outside (a fixed production column above the cap would make the restricted
    /// model infeasible). Batches are handled by rounding the cap up to whole batches.</summary>
    public string? DemandCapUnsafe()
    {
        if(TerminalFg is not null)return "terminal value on finished goods";
        if(ChangePenalties is not null)return "change penalties";
        if(Fixed is not null)for(int p=0;p<P;p++)for(int t=0;t<T;t++)if(Fixed.ContainsKey(X(p,t)))return "fixed production quantity";
        return null;
    }
    public long BigM(int p,int t)
    {
        long m=BigMCapacity(p,t);
        if(DemandBigM&&DemandCapUnsafe() is null)
        {
            long rem=0;for(int k=t;k<T;k++)for(int c=0;c<C;c++)rem+=Dem[p,c,k];
            // phase 9: with mandatory batches the cap must be a whole number of batches (ceil), otherwise serving the remaining
            // demand can need more than rem and the restricted model loses the optimum (measured: 23/108 small plants)
            if(HasBatches&&BatchSize![p]>1){var b=BatchSize[p];rem=(rem+b-1)/b*b;}
            m=Math.Min(m,rem);
        }
        return Math.Max(0,m);
    }
    long BigMCapacity(int p,int t)
    {
        if(!ImpliedBigM)return XMax;
        long hours=(RegHours[t]+OtMax*OtHours-SetupHours[p])/Hours[p];long power=ECap[t]/Kwh[p];
        return Math.Max(0,Math.Min(XMax,Math.Min(hours,power)));
    }
    public static readonly string[] Scenarios=["base","multi-breakdown","raw-shortage","supplier-delay","price-rise","energy-peak",
        "labour-shortage","demand-surge","demand-drop","transport-outage","budget-cut"];

    public static PlantV2 Generate(int products,int periods,int seed,string scenario,bool budgets)
    {
        int materials=Math.Max(3,products/3),suppliers=3,customers=4;
        var r=new Random(seed);var g=new PlantV2{P=products,T=periods,Mat=materials,V=suppliers,C=customers,Scenario=scenario};
        g.Bom=new long[products,materials];g.Dem=new long[products,customers,periods];
        g.UnitCost=new long[products];g.SetupCost=new long[products];g.HoldFg=new long[products];g.Goodwill=new long[products];
        g.Hours=new long[products];g.SetupHours=new long[products];g.Revenue=new long[products];g.Kwh=new long[products];
        for(int p=0;p<products;p++)
        {
            for(int m=0;m<materials;m++)g.Bom[p,m]=r.Next(3)==0?0:r.Next(1,4);
            if(Enumerable.Range(0,materials).All(m=>g.Bom[p,m]==0))g.Bom[p,r.Next(materials)]=1;
            g.UnitCost[p]=r.Next(2,8);g.SetupCost[p]=r.Next(50,200);g.HoldFg[p]=r.Next(1,3);g.Goodwill[p]=r.Next(10,30);
            g.Hours[p]=r.Next(1,4);g.SetupHours[p]=r.Next(5,20);g.Kwh[p]=r.Next(1,5);
            long matCost=0;for(int m=0;m<materials;m++)matCost+=g.Bom[p,m]*6;
            g.Revenue[p]=matCost+g.UnitCost[p]+r.Next(20,60);                    // positive but product-dependent margin
            for(int c=0;c<customers;c++)for(int t=0;t<periods;t++)g.Dem[p,c,t]=r.Next(3)==0?0:r.Next(1,15);
        }
        g.HoldRaw=new long[materials];g.InitRaw=new long[materials];
        for(int m=0;m<materials;m++){g.HoldRaw[m]=1;g.InitRaw[m]=r.Next(50,150);}
        g.Price=new long[suppliers,materials];g.SupCap=new long[suppliers,materials,periods];g.PriceT=new long[suppliers,materials,periods];
        for(int v=0;v<suppliers;v++)for(int m=0;m<materials;m++){g.Price[v,m]=r.Next(2,10);long cap=r.Next(100,400);
            for(int t=0;t<periods;t++){g.SupCap[v,m,t]=cap;g.PriceT[v,m,t]=g.Price[v,m];}}
        g.Transport=Enumerable.Range(0,customers).Select(_=>(long)r.Next(1,6)).ToArray();
        long avgLoad=0,units=0;
        for(int p=0;p<products;p++){long d=0;for(int c=0;c<customers;c++)for(int t=0;t<periods;t++)d+=g.Dem[p,c,t];units+=d;avgLoad+=g.Hours[p]*d/periods+g.SetupHours[p];}
        g.RegHours=Enumerable.Repeat(avgLoad*95/100,periods).ToArray();
        g.OtHours=Math.Max(1,avgLoad/10);g.OtCost=g.OtHours*2;g.OtMax=3;g.XMax=100_000;
        g.TruckCap=Enumerable.Repeat(units/periods*11/10,periods).ToArray();
        g.EPrice=Enumerable.Range(0,periods).Select(t=>(long)(t%4==1?3:t%4==2?2:1)).ToArray();          // time-of-use tariff
        long avgKwh=0;for(int p=0;p<products;p++){long d=0;for(int c=0;c<customers;c++)for(int t=0;t<periods;t++)d+=g.Dem[p,c,t];avgKwh+=g.Kwh[p]*d/periods;}
        g.ECap=Enumerable.Repeat(avgKwh*13/10,periods).ToArray();                                          // contracted peak power
        g.MaintWindow=Math.Max(2,periods/3);g.MaintHours=Math.Max(1,avgLoad/8);g.MaintCost=200;
        // ---- disruptions (several are compound, as requested)
        int a=periods/3,b=Math.Min(periods,a+2);
        switch(scenario)
        {
            case "multi-breakdown": for(int t=a;t<b;t++)g.RegHours[t]=g.RegHours[t]*3/10;for(int t=2*periods/3;t<Math.Min(periods,2*periods/3+1);t++)g.RegHours[t]=g.RegHours[t]/2;break;
            case "raw-shortage": for(int m=0;m<materials;m++){g.InitRaw[m]/=4;for(int v=0;v<suppliers;v++)for(int t=0;t<periods;t++)g.SupCap[v,m,t]/=2;}break;
            case "supplier-delay": for(int m=0;m<materials;m++)foreach(var v in Enumerable.Range(0,suppliers).OrderBy(v=>g.Price[v,m]).Take(2))for(int t=1;t<Math.Min(periods,4);t++)g.SupCap[v,m,t]=0;break;
            case "price-rise": for(int v=0;v<suppliers;v++)for(int m=0;m<materials;m++)for(int t=periods/2;t<periods;t++)g.PriceT[v,m,t]=g.Price[v,m]*13/10+1;break;
            case "energy-peak": for(int t=0;t<periods;t++)if(t%4==1){g.EPrice[t]*=3;g.ECap[t]=g.ECap[t]*6/10;}break;
            case "labour-shortage": g.OtMax=0;for(int t=0;t<periods;t++)g.RegHours[t]=g.RegHours[t]*85/100;break;
            case "demand-surge": for(int t=periods/2;t<Math.Min(periods,periods/2+3);t++)for(int p=0;p<products;p++)for(int c=0;c<customers;c++)g.Dem[p,c,t]=g.Dem[p,c,t]*15/10;break;
            case "demand-drop": for(int t=periods/2;t<periods;t++)for(int p=0;p<products;p++)for(int c=0;c<customers;c++)g.Dem[p,c,t]=g.Dem[p,c,t]*6/10;break;
            case "transport-outage": for(int t=a;t<b;t++)g.TruckCap[t]/=2;break;
        }
        if(budgets||scenario=="budget-cut")
        {   // policy budgets = what a reasonable plan needs, minus a cut in the budget-cut scenario
            long proc=0;for(int m=0;m<materials;m++){long need=0;for(int p=0;p<products;p++){long d=0;for(int c=0;c<customers;c++)for(int t=0;t<periods;t++)d+=g.Dem[p,c,t];need+=g.Bom[p,m]*d;}
                proc+=need*Enumerable.Range(0,suppliers).Min(v=>g.Price[v,m]);}
            long dist=0;for(int p=0;p<products;p++)for(int c=0;c<customers;c++)for(int t=0;t<periods;t++)dist+=g.Dem[p,c,t]*g.Transport[c];
            var cut=scenario=="budget-cut"?80:100;
            g.BudProc=proc*cut/100;g.BudDist=dist*cut/100;g.BudHr=g.OtCost*g.OtMax*periods/3*cut/100;
        }
        return g;
    }

    // ---- columns: x y f r b o z u w
    int Pt=>P*T;int Mt=>Mat*T;int Vmt=>V*Mat*T;int Pct=>P*C*T;
    public int X(int p,int t)=>p*T+t;
    public int Y(int p,int t)=>Pt+p*T+t;
    public int F(int p,int t)=>2*Pt+p*T+t;
    public int Rw(int m,int t)=>3*Pt+m*T+t;
    public int B(int v,int m,int t)=>3*Pt+Mt+(v*Mat+m)*T+t;
    public int O(int t)=>3*Pt+Mt+Vmt+t;
    public int Z(int p,int c,int t)=>3*Pt+Mt+Vmt+T+(p*C+c)*T+t;
    public int U(int p,int c,int t)=>3*Pt+Mt+Vmt+T+Pct+(p*C+c)*T+t;
    public int W(int t)=>3*Pt+Mt+Vmt+T+2*Pct+t;
    public int Columns=>3*Pt+Mt+Vmt+2*T+2*Pct;

    public SparseModel BuildModel()
    {
        var b0=new SparseBuilder($"plant2-{Scenario}-p{P}-t{T}",false);
        var b=new ColumnFixer(b0,Fixed);
        for(int p=0;p<P;p++)for(int t=0;t<T;t++)b.AddColumn(0,XMax,true,UnitCost[p]+Kwh[p]*EPrice[t]+WEnergy*Kwh[p]);
        for(int p=0;p<P;p++)for(int t=0;t<T;t++)b.AddColumn(0,1,true,SetupCost[p]);
        for(int p=0;p<P;p++)for(int t=0;t<T;t++)b.AddColumn(0,null,true,HoldFg[p]+WInventory-(t==T-1&&TerminalFg is not null?TerminalFg[p]:0));
        for(int m=0;m<Mat;m++)for(int t=0;t<T;t++)b.AddColumn(0,null,true,HoldRaw[m]-(t==T-1&&TerminalRaw is not null?TerminalRaw[m]:0));
        for(int v=0;v<V;v++)for(int m=0;m<Mat;m++)for(int t=0;t<T;t++)b.AddColumn(0,SupCap[v,m,t],true,PriceT[v,m,t]);
        for(int t=0;t<T;t++)b.AddColumn(0,OtMax,true,OtCost+WOvertime);
        for(int p=0;p<P;p++)for(int c=0;c<C;c++)for(int t=0;t<T;t++)b.AddColumn(0,null,true,Transport[c]-Revenue[p]);
        for(int p=0;p<P;p++)for(int c=0;c<C;c++)for(int t=0;t<T;t++)b.AddColumn(0,null,true,Goodwill[p]+WLost);
        for(int t=0;t<T;t++)b.AddColumn(0,1,true,MaintCost);
        if(ChangePenalties is {} pen)foreach(var (_,_,wt) in pen){b.AddColumn(0,null,true,wt);b.AddColumn(0,null,true,wt);}
        if(HasCredit)for(int t=0;t<T;t++)b.AddColumn(0,CreditLimit,true,CreditRateBp==0?Q.Zero:Q.Of(CreditRateBp,10000));
        if(HasBatches)for(int p=0;p<P;p++)for(int t=0;t<T;t++)b.AddColumn(0,null,true,Q.Zero);
        if(HasSlack)for(int t=0;t<T;t++)b.AddColumn(0,null,true,CashSlackPenalty!.Value);
        var cols=new List<int>();var vals=new List<long>();
        void Row(Q? lo,Q? hi){b.AddRow(cols.ToArray(),vals.ToArray(),lo,hi);cols.Clear();vals.Clear();}
        void Add(int col,long v){cols.Add(col);vals.Add(v);}
        for(int p=0;p<P;p++)for(int t=0;t<T;t++)
        {
            if(t>0)Add(F(p,t-1),1);Add(X(p,t),1);for(int c=0;c<C;c++)Add(Z(p,c,t),-1);Add(F(p,t),-1);{long rhs=t==0&&InitFg is not null?-InitFg[p]:0;Row(rhs,rhs);}
            Add(X(p,t),1);Add(Y(p,t),-BigM(p,t));Row(null,0);
            for(int c=0;c<C;c++){Add(Z(p,c,t),1);Add(U(p,c,t),1);Row(Dem[p,c,t],Dem[p,c,t]);}
        }
        for(int m=0;m<Mat;m++)for(int t=0;t<T;t++)
        {
            if(t>0){Add(Rw(m,t-1),1);for(int v=0;v<V;v++)Add(B(v,m,t-1),1);}
            for(int p=0;p<P;p++)if(Bom[p,m]>0)Add(X(p,t),-Bom[p,m]);
            Add(Rw(m,t),-1);long rhs=t==0?-InitRaw[m]:0;Row(rhs,rhs);
        }
        for(int t=0;t<T;t++)
        {
            for(int p=0;p<P;p++){Add(X(p,t),Hours[p]);Add(Y(p,t),SetupHours[p]);}Add(O(t),-OtHours);Add(W(t),MaintHours);Row(null,RegHours[t]);
            for(int p=0;p<P;p++)for(int c=0;c<C;c++)Add(Z(p,c,t),1);Row(null,TruckCap[t]);
            for(int p=0;p<P;p++)Add(X(p,t),Kwh[p]);Row(null,ECap[t]);                                   // peak power
        }
        for(int s=0;s+MaintWindow<=T;s+=MaintWindow){for(int t=s;t<s+MaintWindow;t++)Add(W(t),1);Row(1,null);}   // maintenance per window
        if(BudProc is {} bp){for(int v=0;v<V;v++)for(int m=0;m<Mat;m++)for(int t=0;t<T;t++)Add(B(v,m,t),PriceT[v,m,t]);Row(null,bp);}
        if(BudDist is {} bd){for(int p=0;p<P;p++)for(int c=0;c<C;c++)for(int t=0;t<T;t++)Add(Z(p,c,t),Transport[c]);Row(null,bd);}
        if(BudHr is {} bh){for(int t=0;t<T;t++)Add(O(t),OtCost);Row(null,bh);}
        if(CashHeadroom is {} cash)
        {
            long k10=HasCredit&&CreditRateBp!=0?10000:1;   // scale rows to keep the interest coefficients integral
            long sched=0;
            for(int t=0;t<T;t++)
            {
                sched+=ScheduledNetOut?[t]??0;
                long notYet=InflowsAfterOutflows?ScheduledIn?[t]??0:0;
                for(int tau=0;tau<=t;tau++)
                {
                    for(int p=0;p<P;p++){Add(X(p,tau),k10*(UnitCost[p]+Kwh[p]*EPrice[tau]));if(SetupCost[p]!=0)Add(Y(p,tau),k10*SetupCost[p]);
                        for(int c=0;c<C;c++){long k=Transport[c]-(tau+ReceivableDelay+Late<=t?Revenue[p]:0);if(k!=0)Add(Z(p,c,tau),k10*k);}}
                    if(tau+PayDelay<=t)for(int v=0;v<V;v++)for(int m=0;m<Mat;m++)Add(B(v,m,tau),k10*PriceT[v,m,tau]);   // paid after the supplier terms
                    for(int p=0;p<P;p++){var h=(CashHoldFg??HoldFg)[p];if(h!=0)Add(F(p,tau),k10*h);}          // storage is paid in cash too
                    for(int m=0;m<Mat;m++){var h=(CashHoldRaw??HoldRaw)[m];if(h!=0)Add(Rw(m,tau),k10*h);}
                    Add(O(tau),k10*OtCost);Add(W(tau),k10*MaintCost);
                    if(HasCredit&&tau>=1&&CreditRateBp!=0)Add(L(tau-1),CreditRateBp);                       // interest on last period's balance
                }
                if(HasCredit)Add(L(t),-k10);                                                                  // borrowed cash available
                if(HasSlack)Add(SlackCol(t),-k10);                                                             // cash missing (minimum-shortfall mode)
                Row(null,k10*(cash-sched-notYet));
            }
        }
        if(ShelfLife is {} sl)for(int p=0;p<P;p++)if(sl[p]>0)for(int t=0;t<T;t++)
        {   // F(p,t) <= sum of production in the last L periods (+ opening stock while still fresh)
            Add(F(p,t),1);for(int k=Math.Max(0,t-sl[p]+1);k<=t;k++)Add(X(p,k),-1);Row(null,t<sl[p]?(InitFg?[p]??0):0);
        }
        if(HasBatches)for(int p=0;p<P;p++)for(int t=0;t<T;t++){var bs=Math.Max(1,BatchSize![p]);Add(X(p,t),1);Add(N(p,t),-bs);Row(0,0);}
        if(MaxInventory is {} mi)for(int t=0;t<T;t++){for(int p=0;p<P;p++)Add(F(p,t),1);Row(null,mi);}
        if(MaxEnergy is {} me){for(int p=0;p<P;p++)for(int t=0;t<T;t++)Add(X(p,t),Kwh[p]);Row(null,me);}
        if(MaxLost is {} ml){for(int p=0;p<P;p++)for(int c=0;c<C;c++)for(int t=0;t<T;t++)Add(U(p,c,t),1);Row(null,ml);}
        if(MaxOvertime is {} mo){for(int t=0;t<T;t++)Add(O(t),1);Row(null,mo);}
        if(ChangePenalties is {} cps)for(int i=0;i<cps.Count;i++){Add(cps[i].Col,1);Add(Columns+2*i,-1);Add(Columns+2*i+1,1);Row(cps[i].Target,cps[i].Target);}
        foreach(var (cc,vv,up) in Cuts)b.AddRow(cc,vv,null,up);
        return b0.Build();
    }

    /// <summary>Executed columns of periods before k (every per-period column family).</summary>
    public IEnumerable<int> ColumnsBefore(int k)
    {
        for(int t=0;t<Math.Min(k,T);t++)
        {
            for(int p=0;p<P;p++){yield return X(p,t);yield return Y(p,t);yield return F(p,t);for(int c=0;c<C;c++){yield return Z(p,c,t);yield return U(p,c,t);}}
            for(int m=0;m<Mat;m++){yield return Rw(m,t);for(int v=0;v<V;v++)yield return B(v,m,t);}
            yield return O(t);yield return W(t);
        }
    }

    private sealed class ColumnFixer(SparseBuilder b,Dictionary<int,long>? fixedCols)
    {
        private int _next;
        public int AddColumn(Q? lo,Q? hi,bool integer,Q cost)
        {
            var j=_next++;
            if(fixedCols is not null&&fixedCols.TryGetValue(j,out var v))return b.AddColumn(Q.Of(v),Q.Of(v),integer,cost);
            return b.AddColumn(lo,hi,integer,cost);
        }
        public int AddRow(int[] cols,long[] vals,Q? lo,Q? hi)=>b.AddRow(cols,vals,lo,hi);
    }

    /// <summary>Baselines. "siloed": each department plans alone in sequence (maintenance first at the start of each window,
    /// production lot-for-lot on regular hours in goodwill order, procurement cheapest-first within its budget, distribution
    /// cheapest customers first within capacity and budget). "mrp": the same with overtime used when capacity is short
    /// (within the HR budget), maintenance in the least-loaded period of each window, and two-period procurement lookahead.</summary>
    public long[] Baseline(string kind)
    {
        bool mrp=kind=="mrp";var v=new long[Columns];
        var raw=new long[Mat];for(int m=0;m<Mat;m++)raw[m]=InitRaw[m];var fg=InitFg is null?new long[P]:(long[])InitFg.Clone();
        long procLeft=BudProc??long.MaxValue,distLeft=BudDist??long.MaxValue,hrLeft=BudHr??long.MaxValue;
        var load=new long[T];for(int t=0;t<T;t++)for(int p=0;p<P;p++){long d=0;for(int c=0;c<C;c++)d+=Dem[p,c,t];load[t]+=Hours[p]*d;}
        for(int s=0;s+MaintWindow<=T;s+=MaintWindow)
            v[W(mrp?Enumerable.Range(s,MaintWindow).OrderBy(t=>load[t]-RegHours[t]).ThenBy(t=>t).First():s)]=1;
        if(Fixed is not null)for(int t=0;t<T;t++)if(Fixed.TryGetValue(W(t),out var fw))v[W(t)]=fw;   // a fixed maintenance calendar overrides the rule
        // procurement for period 0 production arrives from InitRaw only (lead time); the first orders are placed in t=0
        var order=Enumerable.Range(0,P).OrderByDescending(p=>Revenue[p]+Goodwill[p]).ToArray();
        for(int t=0;t<T;t++)
        {
            long hours=RegHours[t]-MaintHours*v[W(t)];long energy=ECap[t];
            if(mrp)
            {   // overtime when the period's demand needs it, within OtMax and the HR budget
                long need=0;foreach(var p in order){long d=0;for(int c=0;c<C;c++)d+=Dem[p,c,t];d=Math.Max(0,d-fg[p]);if(d>0)need+=SetupHours[p]+Hours[p]*d;}
                long ot=0;while(ot<OtMax&&hours+ot*OtHours<need&&hrLeft>=OtCost*(ot+1))ot++;
                v[O(t)]=ot;hours+=ot*OtHours;hrLeft-=OtCost*ot;
            }
            foreach(var p in order)
            {
                long need=0;for(int c=0;c<C;c++)need+=Dem[p,c,t];need=Math.Max(0,need-fg[p]);if(need==0)continue;
                long byHours=(hours-SetupHours[p])/Hours[p];if(byHours<=0)continue;
                long byMat=long.MaxValue;for(int m=0;m<Mat;m++)if(Bom[p,m]>0)byMat=Math.Min(byMat,raw[m]/Bom[p,m]);
                long q=Math.Min(need,Math.Min(Math.Min(byHours,byMat),energy/Kwh[p]));if(q<=0)continue;
                v[X(p,t)]=q;v[Y(p,t)]=1;hours-=SetupHours[p]+Hours[p]*q;energy-=Kwh[p]*q;fg[p]+=q;for(int m=0;m<Mat;m++)raw[m]-=Bom[p,m]*q;
            }
            long truck=TruckCap[t];
            foreach(var c in Enumerable.Range(0,C).OrderBy(c=>Transport[c]))for(int p=0;p<P;p++)
            {
                long q=Math.Min(Dem[p,c,t],Math.Min(fg[p],truck));if(Transport[c]>0)q=Math.Min(q,distLeft/Transport[c]);
                v[Z(p,c,t)]=q;fg[p]-=q;truck-=q;distLeft-=q*Transport[c];v[U(p,c,t)]=Dem[p,c,t]-q;
            }
            for(int p=0;p<P;p++)v[F(p,t)]=fg[p];
            for(int m=0;m<Mat;m++)v[Rw(m,t)]=raw[m];
            if(t+1<T)for(int m=0;m<Mat;m++)
            {
                long need=0;int look=mrp?2:1;
                for(int k=t+1;k<Math.Min(T,t+1+look);k++)for(int p=0;p<P;p++){long d=0;for(int c=0;c<C;c++)d+=Dem[p,c,k];need+=Bom[p,m]*d;}
                need=Math.Max(0,need-raw[m]);
                foreach(var s in Enumerable.Range(0,V).OrderBy(s=>PriceT[s,m,t]))
                {long q=Math.Min(need,SupCap[s,m,t]);if(PriceT[s,m,t]>0)q=Math.Min(q,procLeft/PriceT[s,m,t]);v[B(s,m,t)]=q;need-=q;raw[m]+=q;procLeft-=q*PriceT[s,m,t];}
            }
        }
        return v;
    }

    public Dictionary<string,double> Breakdown(long[] v)
    {
        double proc=0,prod=0,energy=0,maint=0,inv=0,dist=0,goodwill=0,rev=0,hr=0,served=0,demand=0;
        for(int s=0;s<V;s++)for(int m=0;m<Mat;m++)for(int t=0;t<T;t++)proc+=PriceT[s,m,t]*v[B(s,m,t)];
        for(int p=0;p<P;p++)for(int t=0;t<T;t++){prod+=UnitCost[p]*v[X(p,t)]+SetupCost[p]*v[Y(p,t)];energy+=Kwh[p]*EPrice[t]*v[X(p,t)];inv+=HoldFg[p]*v[F(p,t)];}
        for(int t=0;t<T;t++){hr+=OtCost*v[O(t)];maint+=MaintCost*v[W(t)];}
        for(int m=0;m<Mat;m++)for(int t=0;t<T;t++)inv+=HoldRaw[m]*v[Rw(m,t)];
        for(int p=0;p<P;p++)for(int c=0;c<C;c++)for(int t=0;t<T;t++)
        {dist+=Transport[c]*v[Z(p,c,t)];goodwill+=Goodwill[p]*v[U(p,c,t)];rev+=Revenue[p]*v[Z(p,c,t)];served+=v[Z(p,c,t)];demand+=Dem[p,c,t];}
        return new(){["procurement"]=proc,["production"]=prod,["energy"]=energy,["maintenance"]=maint,["overtime"]=hr,["inventory"]=inv,
            ["distribution"]=dist,["goodwill"]=goodwill,["revenue"]=rev,["profit"]=rev-(proc+prod+energy+maint+hr+inv+dist+goodwill),
            ["serviceLevel"]=Math.Round(served/Math.Max(1,demand),4)};
    }
}
