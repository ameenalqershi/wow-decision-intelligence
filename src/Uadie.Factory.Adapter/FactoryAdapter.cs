using System.Text.Json;
using WowDi.Dml.Lowering;
using WowDi.Dml.Semantics;
using WowDi.Runtime.Governance;
using WowDi.Solver.Planning;
using WowDi.Uadie.Factory.Verification;
using WowDi.Udir;
using WowDi.Research.Sparse;
namespace WowDi.Uadie.Factory.Adapter;

public static class FactoryAdapter
{
    public static AdapterProfile Registration=>new(FactoryProfile.Capabilities,SolverFamily.UadieFactory,NumericEncoding.Binary64ExactInput,
        FactoryProfile.Hash(File.ReadAllBytes(typeof(FactoryAdapter).Assembly.Location)),1,64*1024*1024,TimeSpan.FromMilliseconds(1));
    public static PlannedExecution Plan(ReadOnlyMemory<byte> raw,WorkerBudget budget,bool enabled,CancellationToken ct=default)
    {
        var doc=UdirDocument.Read(raw);FactoryProfile.Admit(doc,ct);
        var norm=ExactNormalizer.Normalize(doc,FactoryProfile.Measurements(),ct);
        if(!norm.Accepted)throw FactoryProfile.Bad(norm.Diagnostic!.Code,norm.Diagnostic.Message);
        var p=SolverPlanner.Plan(norm.Model!,new(FactoryProfile.Identity.RuntimeId,budget,NumericRequirement.ExactInput,true,true,enabled),[Registration],ct:ct);
        if(!p.Accepted)throw FactoryProfile.Bad(p.Assessments.FirstOrDefault()?.Code??"plan.unsupported","No eligible factory adapter.");
        return p.Selection!;
    }
    internal static (FactoryInput Input,Q Offset) Convert(LoweredModel m)
    {
        var cols=m.Columns.ToDictionary(c=>c.SymbolId,StringComparer.Ordinal);
        var rows=m.Rows.ToDictionary(r=>r.ConstraintId,StringComparer.Ordinal);
        var obj=m.Objective??throw FactoryProfile.Bad("factory.objective","Objective required.");
        Q Num(string s)=>FactoryProfile.Number(s);
        int Int(Q x,string label)=>FactoryProfile.Integer(x,label);
        int Cost(string v)=>Int(obj.Terms.Where(t=>t.Column==cols[v].Index).Select(t=>Num(t.Value)/Num(obj.Scale)).SingleOrDefault(),v);
        int Coeff(string r,string v)=>Int(rows[r].Terms.Where(t=>t.Column==cols[v].Index).Select(t=>Num(t.Value)/Num(rows[r].Scale)).SingleOrDefault(),r);
        int Rhs(string r)=>Int(Num(rows[r].RightHandSide)/Num(rows[r].Scale),r);
        int Upper(string v)=>Int(Num(cols[v].Upper),v);
        var ids=cols.Keys.Where(k=>k.EndsWith("_batch1",StringComparison.Ordinal)).Select(k=>k[..^7]).Order(StringComparer.Ordinal).ToArray();
        var products=new List<FactoryProduct>();
        if(!new[]{"labor1","labor2","energy1","energy2","material1","material2","production_budget"}.All(rows.ContainsKey))throw FactoryProfile.Bad("factory.mapping","Missing shared resource row.");
        foreach(var id in ids)
        {
            string b1=id+"_batch1",b2=id+"_batch2",q1=id+"_buy1",q2=id+"_buy2",stock=id+"_stock";
            if(!new[]{b1,b2,q1,q2,stock}.All(cols.ContainsKey)||!rows.ContainsKey(id+"_balance1")||!rows.ContainsKey(id+"_balance2"))
                throw FactoryProfile.Bad("factory.mapping","Incomplete product variables or balances.");
            int Demand(string r,string b)=>Coeff(r,b)==-2?-Rhs(r):Rhs(r);
            products.Add(new(id,Demand(id+"_balance1",b1),Demand(id+"_balance2",b2),Upper(q1),Upper(q2),Upper(stock),
                Cost(b1),Cost(b2),Cost(q1),Cost(q2),Cost(stock),Coeff("labor1",b1),Coeff("energy1",b1),Coeff("material1",b1),Coeff("labor2",b2),Coeff("energy2",b2),Coeff("material2",b2)));
        }
        var f=new FactoryInput(products.ToArray(),new(Rhs("labor1"),Rhs("energy1"),Rhs("material1"),Rhs("labor2"),Rhs("energy2"),Rhs("material2"),Rhs("production_budget")));
        FactoryModel.Admit(f);
        return(f,Num(obj.Offset)/Num(obj.Scale));
    }
    public static PlannedExecution ValidatePlan(ReadOnlyMemory<byte> raw,WorkerBudget budget,bool enabled,CancellationToken ct=default)
    {var p=Plan(raw,budget,enabled,ct);var(f,offset)=Convert(p.Lowered);OriginalFactoryMath.Check(UdirDocument.Read(raw),f,offset,ct);return p;}
    public static byte[] Solve(ReadOnlyMemory<byte> raw,FactoryRunScope scope,WorkerBudget budget,CancellationToken ct=default)
    {
        if(FactoryProfile.Scope(raw,scope.RunId)!=scope)throw FactoryProfile.Bad("factory.scope","Run source mismatch.");
        var plan=Plan(raw,budget,true,ct);var(f,offset)=Convert(plan.Lowered);
        // Independent equivalence check before work, and again in separate verification.
        OriginalFactoryMath.Check(UdirDocument.Read(raw),f,offset,ct);
        var receipt=FactoryProducer.Solve(f);ct.ThrowIfCancellationRequested();
        return JsonSerializer.SerializeToUtf8Bytes(new FactoryProof(FactoryProfile.Id,FactoryProfile.VerifierVersion,scope,IndustrialGeneralMath.StrictMps.SemanticHash(FactoryModel.Compile(f) with{Offset=offset}),f,offset.ToString(),receipt),FactoryProfile.Json);
    }
}
