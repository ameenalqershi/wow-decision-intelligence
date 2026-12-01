using IndustrialGeneralMath;
using WowDi.Research.Sparse;
internal static class FactoryProducer
{
    private sealed record Choice(int B1,int B2,int Stock,int Buy1,int Buy2,long Cost,FactoryResources Use);
    private sealed record Path(long Cost,string Choices);
    private static Choice[] Options(FactoryProduct p)
    {
        var result=new List<Choice>();
        for(int b1=0;b1<=1;b1++)for(int b2=0;b2<=1;b2++)
        {
            int lower=Math.Max(0,Math.Max(2*b1-p.Demand1,p.Demand2-2*b2-p.OutsourceCap2));
            int upper=Math.Min(p.Storage,Math.Min(2*b1+p.OutsourceCap1-p.Demand1,p.Demand2-2*b2));
            if(lower>upper)continue;
            int stock=p.OutsourceCost1-p.OutsourceCost2+p.Holding>=0?lower:upper;
            int q1=p.Demand1-2*b1+stock,q2=p.Demand2-2*b2-stock;
            long cost=checked((long)p.BatchCost1*b1+p.BatchCost2*b2+p.OutsourceCost1*q1+p.OutsourceCost2*q2+p.Holding*stock);
            result.Add(new(b1,b2,stock,q1,q2,cost,new(p.Labor1*b1,p.Energy1*b1,p.Material1*b1,p.Labor2*b2,p.Energy2*b2,p.Material2*b2,p.BatchCost1*b1+p.BatchCost2*b2)));
        }
        return result.ToArray();
    }
    internal static FactoryReceipt Solve(FactoryInput f,int stateLimit=100000,long transitionLimit=2000000)
    {
        if(stateLimit is <1 or >100000||transitionLimit is <1 or >2000000)throw new NotSupportedException("factory budget");
        var m=FactoryModel.Compile(f);string digest=StrictMps.SemanticHash(m);
        var optionsByProduct=f.Products.Select(Options).ToArray();
        var suffix=new FactoryResources[f.Products.Length+1];
        static FactoryResources Cap(FactoryResources a,FactoryResources b)=>new(Math.Min(a.L1,b.L1),Math.Min(a.E1,b.E1),Math.Min(a.M1,b.M1),Math.Min(a.L2,b.L2),Math.Min(a.E2,b.E2),Math.Min(a.M2,b.M2),Math.Min(a.Budget,b.Budget));
        static FactoryResources Subtract(FactoryResources a,FactoryResources b)=>new(a.L1-b.L1,a.E1-b.E1,a.M1-b.M1,a.L2-b.L2,a.E2-b.E2,a.M2-b.M2,a.Budget-b.Budget);
        for(int i=f.Products.Length-1;i>=0;i--)
        {
            if(optionsByProduct[i].Length==0)return new(digest,"ProvenInfeasible",null,null,1,0);
            int Max(int k)=>optionsByProduct[i].Max(o=>o.Use.At(k));
            suffix[i]=suffix[i+1].Add(new(Max(0),Max(1),Max(2),Max(3),Max(4),Max(5),Max(6)));
        }
        var states=new Dictionary<FactoryResources,Path>{{Cap(f.Limits,suffix[0]),new(0,"")}};int peak=1;long transitions=0;
        var watch=System.Diagnostics.Stopwatch.StartNew();
        for(int i=0;i<f.Products.Length;i++)
        {
            var options=optionsByProduct[i];var next=new Dictionary<FactoryResources,Path>();
            foreach(var (remaining,path) in states)
            foreach(var o in options)
            {
                if(++transitions>transitionLimit||watch.Elapsed.TotalSeconds>10)throw new NotSupportedException("factory transition/deadline");
                if(!o.Use.Fits(remaining))continue;
                var use=Cap(Subtract(remaining,o.Use),suffix[i+1]);
                long cost=checked(path.Cost+o.Cost);
                if(next.TryGetValue(use,out var existing)&&existing.Cost<=cost)continue;
                if(!next.ContainsKey(use)&&next.Count>=stateLimit)throw new NotSupportedException("factory state limit");
                next[use]=new(cost,path.Choices+(char)(16*(2*o.B1+o.B2)+o.Stock));
            }
            states=next;peak=Math.Max(peak,states.Count);
            if(states.Count==0)return new(digest,"ProvenInfeasible",null,null,peak,transitions);
        }
        var best=states.Values.MinBy(x=>x.Cost)!;var x=new List<string>();
        for(int i=0;i<f.Products.Length;i++)
        {
            var p=f.Products[i];int c=best.Choices[i],b1=c/32,b2=c/16%2,s=c%16;
            foreach(int v in new[]{b1,b2,p.Demand1-2*b1+s,p.Demand2-2*b2-s,s})x.Add(v.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        return new(digest,"ProvenOptimal",best.Cost.ToString(System.Globalization.CultureInfo.InvariantCulture),x.ToArray(),peak,transitions);
    }
}
