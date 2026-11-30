using System.Text.Json;
using IndustrialGeneralMath;
using WowDi.Research.Sparse;

// All monetary inputs are integer units, all material quantities integer units.
// Outsourcing and intermediate inventory are continuous in the generated model.
internal sealed record FactoryProduct(string Id,int Demand1,int Demand2,int OutsourceCap1,int OutsourceCap2,int Storage,
    int BatchCost1,int BatchCost2,int OutsourceCost1,int OutsourceCost2,int Holding,
    int Labor1,int Energy1,int Material1,int Labor2,int Energy2,int Material2);
internal readonly record struct FactoryResources(int L1,int E1,int M1,int L2,int E2,int M2,int Budget)
{
    internal bool Fits(FactoryResources b)=>L1<=b.L1&&E1<=b.E1&&M1<=b.M1&&L2<=b.L2&&E2<=b.E2&&M2<=b.M2&&Budget<=b.Budget;
    internal FactoryResources Add(FactoryResources b)=>new(checked(L1+b.L1),checked(E1+b.E1),checked(M1+b.M1),checked(L2+b.L2),checked(E2+b.E2),checked(M2+b.M2),checked(Budget+b.Budget));
    internal int At(int i)=>i switch{0=>L1,1=>E1,2=>M1,3=>L2,4=>E2,5=>M2,6=>Budget,_=>throw new ArgumentException("resource")};
}
internal sealed record FactoryInput(FactoryProduct[] Products,FactoryResources Limits);
internal sealed record FactoryReceipt(string Digest,string Status,string? Objective,string[]? X,int PeakStates,long Transitions);
internal static class FactoryModel
{
    internal static void Admit(FactoryInput f)
    {
        if(f.Products is null||f.Products.Any(p=>p is null)||f.Products.Length is <1 or >16||f.Products.Select(x=>x.Id).Distinct(StringComparer.Ordinal).Count()!=f.Products.Length)throw new NotSupportedException("factory product scope");
        if(Enumerable.Range(0,7).Any(i=>f.Limits.At(i)<0||f.Limits.At(i)>10000))throw new NotSupportedException("factory resource scope");
        foreach(var p in f.Products)
        {
            if(string.IsNullOrWhiteSpace(p.Id)||p.Id.Length>32||p.Id.Any(c=>!char.IsAsciiLetterOrDigit(c)&&c!='_'))throw new ArgumentException("product identity");
            if(new[]{p.Demand1,p.Demand2,p.OutsourceCap1,p.OutsourceCap2,p.Storage}.Any(v=>v<0||v>8))throw new NotSupportedException("quantity scope");
            if(new[]{p.BatchCost1,p.BatchCost2,p.OutsourceCost1,p.OutsourceCost2,p.Holding,p.Labor1,p.Energy1,p.Material1,p.Labor2,p.Energy2,p.Material2}.Any(v=>v<0||v>1000))throw new NotSupportedException("cost/resource scope");
        }
    }
    internal static LinearModel Compile(FactoryInput f)
    {
        Admit(f);var vars=new List<Variable>();var rows=new List<LinearRow>();
        var links=Enumerable.Range(0,7).Select(_=>new List<(int,Q)>()).ToArray();
        foreach(var p in f.Products)
        {
            int k=vars.Count;
            vars.Add(new(p.Id+"_batch1",0,1,true,p.BatchCost1));vars.Add(new(p.Id+"_batch2",0,1,true,p.BatchCost2));
            vars.Add(new(p.Id+"_buy1",0,p.OutsourceCap1,false,p.OutsourceCost1));vars.Add(new(p.Id+"_buy2",0,p.OutsourceCap2,false,p.OutsourceCost2));
            vars.Add(new(p.Id+"_stock",0,p.Storage,false,p.Holding));
            rows.Add(new(p.Id+"_balance1",p.Demand1,p.Demand1,[(k,2),(k+2,1),(k+4,-1)]));
            rows.Add(new(p.Id+"_balance2",p.Demand2,p.Demand2,[(k+1,2),(k+3,1),(k+4,1)]));
            int[] a=[p.Labor1,p.Energy1,p.Material1,p.Labor2,p.Energy2,p.Material2];
            for(int i=0;i<6;i++)if(a[i]!=0)links[i].Add((k+(i>=3?1:0),a[i]));
            if(p.BatchCost1!=0)links[6].Add((k,p.BatchCost1));if(p.BatchCost2!=0)links[6].Add((k+1,p.BatchCost2));
        }
        string[] names=["labor1","energy1","material1","labor2","energy2","material2","production_budget"];
        for(int i=0;i<7;i++)rows.Add(new(names[i],null,f.Limits.At(i),links[i].ToArray()));
        return new(false,0,vars.ToArray(),rows.ToArray());
    }
}
