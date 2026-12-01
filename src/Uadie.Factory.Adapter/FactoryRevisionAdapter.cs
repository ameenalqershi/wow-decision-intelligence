using System.Globalization;
using System.Text.Json;
using IndustrialGeneralMath;
using WowDi.Runtime.Governance;
using WowDi.Solver.Contracts;
using WowDi.Uadie.Factory.Verification;
using WowDi.Udir;

namespace WowDi.Uadie.Factory.Adapter;
public sealed record FactoryRevisionResult(byte[] Proof,string Mode,int ReusedProducts,int ReoptimizedProducts);
public static class FactoryRevisionAdapter
{
    public static FactoryRevisionResult Revise(ReadOnlyMemory<byte> raw,FactoryRunScope scope,WorkerBudget budget,
        ReadOnlyMemory<byte> previousRaw,FactoryRunScope previousScope,ReadOnlyMemory<byte> previousProof,CancellationToken ct=default)
    {
        if(FactoryProfile.Scope(raw,scope.RunId)!=scope||scope.TenantId!=previousScope.TenantId||scope.ModelId!=previousScope.ModelId||
            scope.RevisionId==previousScope.RevisionId||scope.RunId==previousScope.RunId)
            throw FactoryProfile.Bad("factory.revisionScope","Expected distinct revisions and runs of the same tenant and model.");
        var old=OriginalFactoryProof.Verify(previousRaw,previousScope,previousProof,ct);
        if(old.Status!=MathematicalStatus.Optimal||old.Incumbent is null)
            throw FactoryProfile.Bad("factory.priorOptimal","A verified optimal prior plan is required.");
        var previous=JsonSerializer.Deserialize<FactoryProof>(previousProof.Span,FactoryProfile.Json)!;
        var plan=FactoryAdapter.Plan(raw,budget,true,ct);var(f,offset)=FactoryAdapter.Convert(plan.Lowered);
        var document=UdirDocument.Read(raw);
        OriginalFactoryMath.Check(document,f,offset,ct);
        byte[] Encode(FactoryReceipt receipt)=>JsonSerializer.SerializeToUtf8Bytes(
            new FactoryProof(FactoryProfile.Id,FactoryProfile.VerifierVersion,scope,StrictMps.SemanticHash(FactoryModel.Compile(f) with{Offset=offset}),f,offset.ToString(),receipt),FactoryProfile.Json);
        FactoryRevisionResult Full()
        {
            ct.ThrowIfCancellationRequested();
            var full=FactoryProducer.Solve(f);
            ct.ThrowIfCancellationRequested();
            return new(Encode(full),"FullFallback",0,f.Products.Length);
        }
        if(document.Model.TimeBasis!=UdirDocument.Read(previousRaw).Model.TimeBasis)return Full();
        var original=previous.Input.Products.ToDictionary(p=>p.Id,StringComparer.Ordinal);
        var unchanged=f.Products.Where(p=>original.TryGetValue(p.Id,out var oldProduct)&&p==oldProduct).ToArray();
        if(unchanged.Length==0)return Full();
        var frozen=unchanged.Select(p=>p.Id).ToHashSet(StringComparer.Ordinal);
        var remaining=f.Products.Where(p=>!frozen.Contains(p.Id)).ToArray();
        var assignments=new Dictionary<string,string[]>(StringComparer.Ordinal);
        FactoryResources used=default;long cost=0;
        try
        {
            foreach(var p in unchanged)
            {
                ct.ThrowIfCancellationRequested();
                var x=new[]{"_batch1","_batch2","_buy1","_buy2","_stock"}.Select(s=>old.Incumbent[p.Id+s]).ToArray();
                int N(int i)=>FactoryProfile.Integer(FactoryProfile.Number(x[i]),p.Id);
                int b1=N(0),b2=N(1);
                used=used.Add(new(p.Labor1*b1,p.Energy1*b1,p.Material1*b1,p.Labor2*b2,p.Energy2*b2,p.Material2*b2,p.BatchCost1*b1+p.BatchCost2*b2));
                cost=checked(cost+(long)p.BatchCost1*b1+(long)p.BatchCost2*b2+(long)p.OutsourceCost1*N(2)+(long)p.OutsourceCost2*N(3)+(long)p.Holding*N(4));
                assignments.Add(p.Id,x);
            }
            if(!used.Fits(f.Limits))throw new InvalidOperationException("retained plan exceeds revised capacity");
            int R(int i)=>f.Limits.At(i)-used.At(i);
            int peak=0;long transitions=0;
            if(remaining.Length>0)
            {
                var repair=FactoryProducer.Solve(new(remaining,new(R(0),R(1),R(2),R(3),R(4),R(5),R(6))));
                if(repair.Status!="ProvenOptimal"||repair.X is null||repair.Objective is null)throw new InvalidOperationException("restricted repair has no certified candidate");
                cost=checked(cost+long.Parse(repair.Objective,CultureInfo.InvariantCulture));
                for(int i=0;i<remaining.Length;i++)assignments.Add(remaining[i].Id,repair.X[(i*5)..(i*5+5)]);
                peak=repair.PeakStates;transitions=repair.Transitions;
            }
            var candidate=new FactoryReceipt(StrictMps.SemanticHash(FactoryModel.Compile(f)),"ProvenOptimal",cost.ToString(CultureInfo.InvariantCulture),
                f.Products.SelectMany(p=>assignments[p.Id]).ToArray(),peak,transitions);
            // Recompute the optimum over ALL original products. A restricted optimum is never sufficient.
            FactoryVerifier.Replay(f,candidate);
            ct.ThrowIfCancellationRequested();
            return new(Encode(candidate),"BoundedRepair",unchanged.Length,remaining.Length);
        }
        catch(Exception e)when(e is InvalidOperationException or NotSupportedException or OverflowException or FormatException or WowDi.Contracts.ContractException)
        {return Full();}
    }
}
