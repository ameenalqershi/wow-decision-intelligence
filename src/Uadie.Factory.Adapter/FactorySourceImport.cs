using System.Collections.Immutable;
using System.Globalization;
using WowDi.Udir;
using WowDi.Uadie.Factory.Verification;
namespace WowDi.Uadie.Factory.Adapter;

// Explicit two-day source profile, not the machine scheduling pilot schema.
public static class FactorySourceImport
{
    public static byte[] Compile(ReadOnlyMemory<byte> raw,CancellationToken ct=default)
    {
        var (s,f,digest,length)=FactorySourceAdmission.Read(raw);
        var span=new SourceSpan("factory-source",0,length);
        var types=new List<ScalarType>{new("batch",ScalarKind.Integer,"batch"),new("bool",ScalarKind.Boolean)};
        foreach(string unit in new[]{"item","labor","energy","material","cost","item/batch","labor/batch","energy/batch","material/batch","cost/batch","cost/item"})
            types.Add(new(unit.Replace("/","_per_",StringComparison.Ordinal),ScalarKind.Rational,unit));
        var symbols=new List<Symbol>();var expr=new List<Expression>();var rows=new List<Constraint>();var ids=new Dictionary<string,string>(StringComparer.Ordinal);
        string E(Operation op,string type,string[] args,string? value=null,string? symbol=null)
        {
            string id="e"+(expr.Count+1).ToString(CultureInfo.InvariantCulture);expr.Add(new(id,op,type,[..args],span,value,symbol));return id;
        }
        string L(string v,string type)=>E(Operation.Literal,type,[],v);
        string N(int v,string type)=>L(v.ToString(CultureInfo.InvariantCulture),type);
        string V(string name,string type,int upper)
        {
            symbols.Add(new(name,SymbolRole.Variable,type,span,"0",upper.ToString(CultureInfo.InvariantCulture)));
            return ids[name]=E(Operation.Symbol,type,[],symbol:name);
        }
        string M(string name,int c,string result,string unit)=>E(Operation.Multiply,result,[ids[name],N(c,unit)]);
        string Sum(IEnumerable<string> terms,string type)
        {
            using var i=terms.GetEnumerator();if(!i.MoveNext())return N(0,type);string result=i.Current;
            while(i.MoveNext())result=E(Operation.Add,type,[result,i.Current]);return result;
        }
        void Row(string name,Operation op,IEnumerable<string> terms,int rhs,string unit)=>rows.Add(new(name,E(op,"bool",[Sum(terms,unit),N(rhs,unit)]),true,span));
        var objective=new List<string>{L(s.ObjectiveOffset,"cost")};var resources=Enumerable.Range(0,7).Select(_=>new List<string>()).ToArray();
        foreach(var p in f.Products)
        {
            ct.ThrowIfCancellationRequested();
            string b1=p.Id+"_batch1",b2=p.Id+"_batch2",q1=p.Id+"_buy1",q2=p.Id+"_buy2",stock=p.Id+"_stock";
            V(b1,"batch",1);V(b2,"batch",1);V(q1,"item",p.OutsourceCap1);V(q2,"item",p.OutsourceCap2);V(stock,"item",p.Storage);
            Row(p.Id+"_balance1",Operation.Equal,[M(b1,2,"item","item_per_batch"),ids[q1],E(Operation.Negate,"item",[ids[stock]])],p.Demand1,"item");
            Row(p.Id+"_balance2",Operation.Equal,[M(b2,2,"item","item_per_batch"),ids[q2],ids[stock]],p.Demand2,"item");
            objective.AddRange([M(b1,p.BatchCost1,"cost","cost_per_batch"),M(b2,p.BatchCost2,"cost","cost_per_batch"),M(q1,p.OutsourceCost1,"cost","cost_per_item"),M(q2,p.OutsourceCost2,"cost","cost_per_item"),M(stock,p.Holding,"cost","cost_per_item")]);
            int[] usage=[p.Labor1,p.Energy1,p.Material1,p.Labor2,p.Energy2,p.Material2];
            string[] units=["labor","energy","material","labor","energy","material"];
            for(int j=0;j<6;j++)resources[j].Add(M(j<3?b1:b2,usage[j],units[j],units[j]+"_per_batch"));
            resources[6].AddRange([M(b1,p.BatchCost1,"cost","cost_per_batch"),M(b2,p.BatchCost2,"cost","cost_per_batch")]);
        }
        string[] names=["labor1","energy1","material1","labor2","energy2","material2","production_budget"];
        string[] u=["labor","energy","material","labor","energy","material","cost"];
        for(int i=0;i<7;i++)Row(names[i],Operation.LessOrEqual,resources[i],f.Limits.At(i),u[i]);
        var goal=new Objective("cost",Sum(objective,"cost"),Direction.Minimize,1,"1","0",span);
        var model=new Model(s.TenantId,s.ModelId,s.RevisionId,"udir/1",[digest],[new("factory-source",digest,length)],new("factory","UTC",s.PeriodOrigin,"day"),[..types],[..symbols],[..expr],[..rows],[goal],[],["integer.linear","rational.linear"]);
        var result=UdirDocument.Create(model).Write();FactorySourceAdmission.VerifyMapping(raw,result,ct);return result;
    }
}
