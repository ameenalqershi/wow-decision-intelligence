using WowDi.ModelRegistry;
using WowDi.Verification.Evidence;
using WowDi.Uadie.Factory.Runtime;
using WowDi.Uadie.Factory.Verification;
using WowDi.Uadie.Factory.Adapter;
using WowDi.Verification.Bounds;
using WowDi.Solver.Contracts;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using WowDi.Contracts;
using WowDi.DecisionGraph;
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
if(args is ["store",var directory,var sourcePath,var modelPath,var evidencePath,var resultPath,var started,var finished])
{
    var watch=Stopwatch.StartNew();
    var source=FactoryWire.ReadBounded(sourcePath,FactorySourceAdmission.MaximumBytes);
    var raw=FactoryWire.ReadBounded(modelPath,1024*1024);
    FactorySourceAdmission.VerifyMapping(source,raw);
    var doc=UdirDocument.Read(raw);var m=doc.Model;
    Need(doc.Write().AsSpan().SequenceEqual(raw),"canonical UDIR required");
    var saved=JsonSerializer.Deserialize<FactorySavedEvidence>(FactoryWire.ReadBounded(evidencePath,512*1024),FactoryWire.Options)!;
    Need(saved.Contract==FactoryRuntime.EvidenceContract&&saved.Scope==FactoryProfile.Scope(raw,saved.Scope.RunId),"saved scope");
    using var result=JsonDocument.Parse(File.ReadAllBytes(resultPath));
    var fields=result.RootElement.GetProperty("payload").GetProperty("fields");
    long Num(string k)=>long.Parse(fields.GetProperty(k).GetString()!,System.Globalization.CultureInfo.InvariantCulture);
    Need(fields.GetProperty("verified").GetString()=="true"&&fields.GetProperty("saved").GetString()=="true","CLI acceptance");
    Directory.CreateDirectory(directory);
    var registry=new SqliteModelRegistry(Path.Combine(directory,"registry.sqlite"));
    var graph=Graph(doc);registry.Save(m.TenantId,doc,graph,new Dictionary<string,ReadOnlyMemory<byte>>{{Hash(source),source}});
    var revision=registry.Find(m.TenantId,m.ModelId,m.RevisionId)!;
    var invocation=new RunInvocation("attempt1",FactoryProfile.Hash(File.ReadAllBytes(typeof(FactoryAdapter).Assembly.Location)),
        "udir/1","local-planner/1",FactoryProfile.Id,FactoryProfile.ArtifactSha256(),FactoryProfile.Identity.RuntimeId,
        "delegated-linux-test",Environment.ProcessorCount,GC.GetGCMemoryInfo().TotalAvailableMemoryBytes,1,256*1024*1024,30000,null,
        DateTimeOffset.Parse(started).ToUniversalTime(),DateTimeOffset.Parse(finished).ToUniversalTime(),false,1);
    var e=EvidenceRecord.CaptureFactory(revision,m.TenantId,saved.Scope.RunId,invocation,saved.Proof,new(Num("elapsedMs"),null,Num("workerPeakBytes")));
    Need(e.Assessment.Status==saved.Verification.Status&&e.Assessment.Incumbent==saved.Verification.Objective&&e.Assessment.Bound==saved.Verification.Bound,"CLI and S10 mismatch");
    var store=new SqliteEvidenceStore(Path.Combine(directory,"evidence.sqlite"),registry);
    var key=store.Save(m.TenantId,e);Need(store.Save(m.TenantId,e)==key,"idempotency");
    var package=EvidencePackage.Export(e);File.WriteAllBytes(Path.Combine(directory,"evidence.wdie"),package);
    File.WriteAllText(Path.Combine(directory,"key.json"),JsonSerializer.Serialize(key));
    File.WriteAllText(Path.Combine(directory,"package.sha256"),Hash(package));
    Console.WriteLine(JsonSerializer.Serialize(new{key,e.Assessment.Status,e.Assessment.Strength,e.Assessment.Incumbent,e.Assessment.Bound,graphNodes=graph.Entities.Count,graphEdges=graph.Relationships.Count,packageBytes=package.Length,elapsedMs=watch.ElapsedMilliseconds,peakBytes=Process.GetCurrentProcess().PeakWorkingSet64}));
    return 0;
}
if(args is ["reopen",var root])
{
    var watch=Stopwatch.StartNew();
    var key=JsonSerializer.Deserialize<EvidenceKey>(File.ReadAllText(Path.Combine(root,"key.json")))!;
    var registry=new SqliteModelRegistry(Path.Combine(root,"registry.sqlite"));
    var store=new SqliteEvidenceStore(Path.Combine(root,"evidence.sqlite"),registry);
    var record=store.Find(key.TenantId,key)??throw new InvalidOperationException("missing evidence");
    var revision=registry.Find(key.TenantId,key.ModelId,key.RevisionId)!;
    var package=File.ReadAllBytes(Path.Combine(root,"evidence.wdie"));
    var replay=EvidencePackage.Replay(revision,key.TenantId,key.EvidenceId,File.ReadAllText(Path.Combine(root,"package.sha256")),package);
    Need(replay.EvidenceId==record.EvidenceId&&replay.Assessment.Incumbent==record.Assessment.Incumbent,"portable identity");
    Console.WriteLine(JsonSerializer.Serialize(new{key,replay.Assessment.Status,replay.Assessment.Strength,replay.Assessment.Incumbent,replay.Assessment.Bound,elapsedMs=watch.ElapsedMilliseconds,peakBytes=Process.GetCurrentProcess().PeakWorkingSet64}));
    return 0;
}
return 2;
