using System.Collections.Immutable;
using WowDi.Solver.Contracts;
using WowDi.Udir;
using WowDi.Verification.Independent;
using WowDi.Research.Sparse;
namespace WowDi.Uadie.Factory.Verification;

internal static class OriginalFactoryMath
{
    private sealed record Form(Q Constant,Dictionary<string,Q> Terms)
    {
        internal Form Scale(Q q)=>new(Constant*q,Terms.Where(x=>q.Sign!=0).ToDictionary(x=>x.Key,x=>x.Value*q,StringComparer.Ordinal));
        internal Form Add(Form b,Q sign)
        {var t=new Dictionary<string,Q>(Terms,StringComparer.Ordinal);foreach(var (k,v) in b.Terms){var n=t.GetValueOrDefault(k)+sign*v;if(n.Sign==0)t.Remove(k);else t[k]=n;}return new(Constant+sign*b.Constant,t);}
    }
    internal static void Check(UdirDocument doc,FactoryInput f,Q offset,CancellationToken ct)
    {
        FactoryProfile.Admit(doc,ct);FactoryModel.Admit(f);
        var m=doc.Model;var values=new Dictionary<string,Form>(StringComparer.Ordinal);
        var nodes=m.Expressions.ToDictionary(x=>x.Id,StringComparer.Ordinal);
        var remaining=nodes.Values.ToDictionary(x=>x.Id,x=>x.Arguments.Length,StringComparer.Ordinal);
        var parents=nodes.Keys.ToDictionary(x=>x,_=>new List<string>(),StringComparer.Ordinal);
        foreach(var e in nodes.Values)foreach(var child in e.Arguments)parents[child].Add(e.Id);
        var ready=new Queue<string>(remaining.Where(x=>x.Value==0).Select(x=>x.Key));
        var predicates=new Dictionary<string,(Operation Op,Form F)>(StringComparer.Ordinal);
        int count=0,work=0;
        while(ready.TryDequeue(out var id))
        {
            ct.ThrowIfCancellationRequested();var e=nodes[id];count++;
            Form Get(int i)=>values.TryGetValue(e.Arguments[i],out var v)?v:throw FactoryProfile.Bad("factory.affine","Boolean expression used as a number.");
            if(e.Op is Operation.Equal or Operation.LessOrEqual or Operation.GreaterOrEqual)
                predicates.Add(id,(e.Op,Get(0).Add(Get(1),-1)));
            else
            {
                Form result=e.Op switch
                {
                    Operation.Literal=>new(FactoryProfile.Number(e.Literal!),new(StringComparer.Ordinal)),
                    Operation.Symbol=>new(0,new(StringComparer.Ordinal){{e.SymbolId!,1}}),
                    Operation.Negate=>Get(0).Scale(-1),
                    Operation.Add=>Get(0).Add(Get(1),1),
                    Operation.Subtract=>Get(0).Add(Get(1),-1),
                    Operation.Multiply when Get(0).Terms.Count==0=>Get(1).Scale(Get(0).Constant),
                    Operation.Multiply when Get(1).Terms.Count==0=>Get(0).Scale(Get(1).Constant),
                    Operation.Divide when Get(1).Terms.Count==0&&Get(1).Constant.Sign!=0=>Get(0).Scale(1/Get(1).Constant),
                    _=>throw FactoryProfile.Bad("factory.affine","Non-affine or unsupported original expression.")
                };
                work=checked(work+result.Terms.Count+1);
                if(work>250000)throw FactoryProfile.Bad("factory.work","Original affine verification budget exhausted.");
                values.Add(id,result);
            }
            foreach(var parent in parents[id])if(--remaining[parent]==0)ready.Enqueue(parent);
        }
        if(count!=nodes.Count)throw FactoryProfile.Bad("factory.dag","Original expression graph invalid.");
        var compiled=FactoryModel.Compile(f);var vars=compiled.Variables.ToDictionary(v=>v.Name,StringComparer.Ordinal);
        if(vars.Count!=m.Symbols.Length||compiled.Rows.Length!=m.Constraints.Length)throw FactoryProfile.Bad("factory.mapping","Missing or extra variables or rows.");
        var types=m.Types.ToDictionary(t=>t.Id,StringComparer.Ordinal);
        foreach(var v in m.Symbols)
        {
            if(!vars.TryGetValue(v.Id,out var a)||a.Integer!=(types[v.TypeId].Kind==ScalarKind.Integer)||
               a.Lower!=FactoryProfile.Number(v.Lower!)||a.Upper!=FactoryProfile.Number(v.Upper!))
                throw FactoryProfile.Bad("factory.mapping","Original variable domain mismatch.");
        }
        bool EqualTerms(Dictionary<string,Q> terms,IEnumerable<(string Name,Q Value)> expected)
        {
            var a=expected.Where(t=>t.Value.Sign!=0).ToDictionary(t=>t.Name,t=>t.Value,StringComparer.Ordinal);
            return a.Count==terms.Count&&a.All(x=>terms.TryGetValue(x.Key,out var q)&&q==x.Value);
        }
        var rows=compiled.Rows.ToDictionary(r=>r.Name,StringComparer.Ordinal);
        foreach(var r in m.Constraints)
        {
            if(!rows.TryGetValue(r.Id,out var expected)||!predicates.TryGetValue(r.PredicateId,out var p)||
                !EqualTerms(p.F.Terms,expected.Terms.Select(t=>(compiled.Variables[t.Column].Name,t.Value))))
                throw FactoryProfile.Bad("factory.mapping","Original row coefficient mismatch.");
            Q rhs=-p.F.Constant;
            bool match=p.Op switch{Operation.Equal=>expected.Lower==rhs&&expected.Upper==rhs,
                Operation.LessOrEqual=>expected.Lower is null&&expected.Upper==rhs,
                Operation.GreaterOrEqual=>expected.Upper is null&&expected.Lower==rhs,_=>false};
            if(!match)throw FactoryProfile.Bad("factory.mapping","Original row relation or right-hand side mismatch.");
        }
        var obj=values[m.Objectives[0].ExpressionId];
        if(obj.Constant!=offset||!EqualTerms(obj.Terms,compiled.Variables.Select(v=>(v.Name,v.Cost))))
            throw FactoryProfile.Bad("factory.mapping","Original objective coefficient or constant mismatch.");
    }
}
public static class OriginalFactoryProof
{
    public static FactoryVerificationResult Verify(ReadOnlyMemory<byte> raw,FactoryRunScope expected,ReadOnlyMemory<byte> proof,CancellationToken ct=default)
    {
        ct.ThrowIfCancellationRequested();
        if(proof.Length is <1 or >FactoryProfile.MaxProofBytes)throw FactoryProfile.Bad("factory.proofSize","Invalid proof size.");
        var scope=FactoryProfile.Scope(raw,expected.RunId);
        if(scope!=expected)throw FactoryProfile.Bad("factory.scope","Source or run identity mismatch.");
        var doc=UdirDocument.Read(raw);
        var envelope=System.Text.Json.JsonSerializer.Deserialize<FactoryProof>(proof.Span,FactoryProfile.Json)??throw FactoryProfile.Bad("factory.proof","Missing proof.");
        if(envelope.Profile!=FactoryProfile.Id||envelope.VerifierVersion!=FactoryProfile.VerifierVersion||envelope.Scope!=expected)
            throw FactoryProfile.Bad("factory.scope","Proof belongs to another model, run or revision.");
        Q offset=FactoryProfile.Number(envelope.Offset);
        OriginalFactoryMath.Check(doc,envelope.Input,offset,ct);
        var model=FactoryModel.Compile(envelope.Input);
        if(envelope.SemanticSha256!=IndustrialGeneralMath.StrictMps.SemanticHash(model with{Offset=offset}))throw FactoryProfile.Bad("factory.semantic","Mathematical proof digest mismatch.");
        ct.ThrowIfCancellationRequested();
        FactoryVerifier.Replay(envelope.Input,envelope.Receipt);
        ct.ThrowIfCancellationRequested();
        var status=envelope.Receipt.Status=="ProvenInfeasible"?MathematicalStatus.Infeasible:MathematicalStatus.Optimal;
        var objective=doc.Model.Objectives.Single();
        ImmutableDictionary<string,string>? x=null;string? value=null;
        if(status==MathematicalStatus.Optimal)
        {
            x=model.Variables.Select((v,i)=>(v.Name,Value:envelope.Receipt.X![i])).ToImmutableDictionary(t=>t.Name,t=>t.Value,StringComparer.Ordinal);
            value=(FactoryProfile.Number(envelope.Receipt.Objective!)+offset).ToString();
            var candidate=new SolverResult(scope.TenantId,scope.ModelId,scope.RevisionId,scope.RunId,FactoryProfile.Identity,
                MathematicalStatus.Feasible,Termination.Completed,x,[new(objective.Id,value,null,"0","0")],null,new(null,null,null));
            candidate.ValidateAgainst(doc,FactoryProfile.Capabilities);
            var check=OriginalVerifier.Check(doc,FactoryProfile.Measurements(),new(scope.TenantId,scope.ModelId,scope.RevisionId,scope.RunId,scope.CanonicalSha256),candidate,ct:ct,allowRationalLinear:true);
            if(!check.Accepted)throw FactoryProfile.Bad("factory.originalPrimal","Original UDIR feasibility or objective verification failed.");
        }
        return new(scope,FactoryProfile.Hash(proof.Span),FactoryProfile.VerifierVersion,FactoryProfile.ArtifactSha256(),envelope.SemanticSha256,status,x,objective.Id,value,value,"cost",doc.Model.Constraints.Length);
    }
}
