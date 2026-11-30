using System.Security.Cryptography;
using System.Text.Json;
using WowDi.Contracts;
using WowDi.DecisionGraph;
using WowDi.Hosting;
using WowDi.Udir;

static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
static void Need(bool value,string reason){if(!value)throw new InvalidOperationException(reason);}
static DecisionGraphSnapshot Graph(UdirDocument doc)
{
    var m=doc.Model;
    var expressions=m.Expressions.ToDictionary(e=>e.Id,StringComparer.Ordinal);
    var nodes=new List<GraphEntity>();var edges=new List<RelationshipInput>();
    SourceStamp Stamp(string id)=>new("factory-source",id,"factory-udir/1",DateTimeOffset.Parse(m.TimeBasis.Origin,System.Globalization.CultureInfo.InvariantCulture));
    foreach(var v in m.Symbols)nodes.Add(new("var:"+v.Id,EntityKind.Variable,Stamp(v.Id)));
    string[] References(string root)
    {
        var visited=new HashSet<string>(StringComparer.Ordinal);var vars=new SortedSet<string>(StringComparer.Ordinal);
        var pending=new Stack<string>();pending.Push(root);
        while(pending.TryPop(out var id))
        {
            if(!visited.Add(id))continue;
            var e=expressions[id];if(e.Op==Operation.Symbol)vars.Add("var:"+e.SymbolId);
            foreach(var child in e.Arguments)pending.Push(child);
        }
        return vars.ToArray();
    }
    foreach(var c in m.Constraints){string id="constraint:"+c.Id;nodes.Add(new(id,EntityKind.Constraint,Stamp(c.Id)));edges.Add(new("scope:"+id,RelationKind.ConstraintScope,id,References(c.PredicateId),Stamp(c.Id)));}
    foreach(var o in m.Objectives){string id="objective:"+o.Id;nodes.Add(new(id,EntityKind.Objective,Stamp(o.Id)));edges.Add(new("scope:"+id,RelationKind.ObjectiveScope,id,References(o.ExpressionId),Stamp(o.Id)));}
    return DecisionGraphSnapshot.Create(new(m.TenantId,m.ModelId,m.RevisionId),nodes,edges);
}
if(args is ["store",var workspace,var backup,var source,var model,var evidence,var run])
{
    var raw=File.ReadAllBytes(source);var udir=File.ReadAllBytes(model);var proof=File.ReadAllBytes(evidence);
    var doc=UdirDocument.Read(udir);var m=doc.Model;
    Need(doc.Write().AsSpan().SequenceEqual(udir),"source must be canonical");
    var w=LocalWorkspace.Create(workspace,m.TenantId);
    var graph=Graph(doc);w.SaveRevision(doc,graph,new Dictionary<string,ReadOnlyMemory<byte>>{{Hash(raw),raw}});
    var first=LocalRunArtifacts.Store(w,m.ModelId,m.RevisionId,run,proof);
    var retry=LocalRunArtifacts.Store(w,m.ModelId,m.RevisionId,run,proof);
    Need(first.Digest==retry.Digest,"idempotency");
    bool conflict=false;try{LocalRunArtifacts.Store(w,m.ModelId,m.RevisionId,run,new byte[]{1,2,3});}catch(ContractException){conflict=true;}
    Need(conflict,"conflicting run not rejected");
    var archive=LocalRevisionTransfer.Export(w,m.ModelId,m.RevisionId);
    var restored=WorkspaceBackup.RestoreCopy(w,backup);
    var second=LocalRunArtifacts.Find(restored,m.ModelId,m.RevisionId,run);
    Need(second is not null&&second.Digest==first.Digest,"restored artifact identity");
    Need(LocalRevisionTransfer.Export(restored,m.ModelId,m.RevisionId).Digest==archive.Digest,"restored model identity");
    Console.WriteLine(JsonSerializer.Serialize(new{stored=true,kind="UnverifiedRunArtifact",first.Digest,archiveDigest=archive.Digest,graphNodes=graph.Entities.Count,graphEdges=graph.Relationships.Count,conflictRejected=conflict}));
    return 0;
}
if(args is ["reopen",var directory,var modelId,var revisionId,var runId,var output])
{
    var w=LocalWorkspace.Open(directory);var r=w.FindRevision(modelId,revisionId)??throw new InvalidOperationException("revision");
    var a=LocalRunArtifacts.Find(w,modelId,revisionId,runId)??throw new InvalidOperationException("artifact");
    Need(r.Inputs.Count==1,"expected exactly one input");
    var raw=r.Inputs.Single().Value.ToArray();var modelBytes=r.Document.Write();var proof=a.Bytes.ToArray();
    Directory.CreateDirectory(output);
    foreach(var (name,bytes) in new[]{("source.json",raw),("model.udir.json",modelBytes),("evidence.json",proof)})
    {using var file=new FileStream(Path.Combine(output,name),FileMode.CreateNew);file.Write(bytes);}
    Console.WriteLine(JsonSerializer.Serialize(new{reopened=true,kind="UnverifiedRunArtifact",source=Hash(raw),model=Hash(modelBytes),artifact=Hash(proof),a.Digest}));
    return 0;
}
return 2;
