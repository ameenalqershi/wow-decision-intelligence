using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using WowDi.Contracts;
using WowDi.DecisionGraph;
using WowDi.ModelRegistry;
using WowDi.Runtime.Governance;
using WowDi.Solver.Contracts;
using WowDi.Uadie.Factory.Adapter;
using WowDi.Uadie.Factory.Verification;
using WowDi.Udir;
using WowDi.Verification.Bounds;
using Xunit;

namespace WowDi.Verification.Evidence.Tests;

public sealed class FactoryEvidenceTests:IDisposable
{
    private readonly DirectoryInfo dir=Directory.CreateTempSubdirectory("wowdi-factory-s10-");
    private string RegistryPath=>Path.Combine(dir.FullName,"registry.sqlite");
    private string EvidencePath=>Path.Combine(dir.FullName,"evidence.sqlite");
    private StoredRevision Register(bool infeasible=false,string tenant="internal-demo",string revision="r1")
    {
        var source=JsonNode.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"Fixtures","factory-production.json")))!;
        source["tenantId"]=tenant;source["revisionId"]=revision;
        if(infeasible)
        {
            foreach(var p in source["products"]!.AsArray()){p!["outsourceCap1"]=0;p["outsourceCap2"]=0;}
            foreach(string key in new[]{"l1","e1","m1","l2","e2","m2","budget"})source["limits"]![key]=0;
        }
        var raw=System.Text.Encoding.UTF8.GetBytes(source.ToJsonString());
        var doc=UdirDocument.Read(FactorySourceImport.Compile(raw));var m=doc.Model;
        var registry=new SqliteModelRegistry(RegistryPath);
        registry.Save(tenant,doc,DecisionGraphSnapshot.Create(new(tenant,m.ModelId,revision),[],[]),
            new Dictionary<string,ReadOnlyMemory<byte>>{{FactoryProfile.Hash(raw),raw}});
        return registry.Find(tenant,m.ModelId,revision)!;
    }
    private static RunInvocation Invocation(string attempt="attempt1")=>new(attempt,new string('a',64),"compiler/1","planner/1",FactoryProfile.Id,
        FactoryProfile.ArtifactSha256(),FactoryProfile.Identity.RuntimeId,"test-host",1,512L*1024*1024,1,256*1024*1024,30000,null,
        DateTimeOffset.UnixEpoch,DateTimeOffset.UnixEpoch.AddSeconds(1),false,1);
    private static byte[] Proof(StoredRevision r,string run="run1")=>FactoryAdapter.Solve(r.Document.Write(),FactoryProfile.Scope(r.Document.Write(),run),
        new WorkerBudget(1,256*1024*1024,TimeSpan.FromSeconds(30)));
    private static EvidenceRecord Capture(StoredRevision r,byte[]? proof=null,string run="run1",string attempt="attempt1")=>
        EvidenceRecord.CaptureFactory(r,r.Document.Model.TenantId,run,Invocation(attempt),proof??Proof(r,run),new(100,null,20000));
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FactoryProofPersistsAndReplaysWithSameEvidenceIdentity(bool infeasible)
    {
        var r=Register(infeasible);var e=Capture(r);var tenant=r.Document.Model.TenantId;
        Assert.Equal(EvidenceRecord.FactoryVerifierProfile,e.Manifest.VerifierProfile);
        Assert.Equal(EvidenceStrength.IndependentExactFactoryProof,e.Assessment.Strength);
        Assert.Equal(infeasible?MathematicalStatus.Infeasible:MathematicalStatus.Optimal,e.Assessment.Status);
        Assert.Equal(infeasible?null:"151",e.Assessment.Incumbent);
        Assert.Equal(e.Assessment.Incumbent,e.Assessment.Bound);
        var store=new SqliteEvidenceStore(EvidencePath,new SqliteModelRegistry(RegistryPath));
        var key=store.Save(tenant,e);Assert.Equal(key,store.Save(tenant,e));
        var found=new SqliteEvidenceStore(EvidencePath,new SqliteModelRegistry(RegistryPath)).Find(tenant,key)!;
        Assert.Equal(e.EvidenceId,found.EvidenceId);
        var package=EvidencePackage.Export(found);
        Assert.Equal(e.EvidenceId,EvidencePackage.Replay(r,tenant,e.EvidenceId,FactoryProfile.Hash(package),package).EvidenceId);
        package[^1]^=1;
        Assert.Throws<ContractException>(()=>EvidencePackage.Replay(r,tenant,e.EvidenceId,FactoryProfile.Hash(package),package));
        Assert.Throws<ContractException>(()=>store.Find("other",key));
    }
    [Fact]
    public void RejectWrongProofRevisionSourceAndVerifierBuild()
    {
        var r=Register();var p=Proof(r);
        var wrong=Register(revision:"r2");Assert.Throws<ContractException>(()=>Capture(wrong,p));
        Assert.Throws<ContractException>(()=>Capture(r,p,run:"wrong"));
        var n=JsonNode.Parse(p)!;n["receipt"]!["objective"]="0";
        Assert.ThrowsAny<Exception>(()=>Capture(r,System.Text.Encoding.UTF8.GetBytes(n.ToJsonString())));
        Assert.Throws<ContractException>(()=>EvidenceRecord.CaptureFactory(r,r.Document.Model.TenantId,"run1",
            Invocation() with{VerifierBuildSha256=new string('0',64)},p,new(null,null,null)));
        var altered=r with{Inputs=r.Inputs.SetItem(r.Inputs.Keys.Single(),[1,2,3])};
        Assert.Throws<ContractException>(()=>Capture(altered,p));
    }
    [Fact]
    public void RehashedFalseAssessmentAndProofFailReplay()
    {
        var r=Register();var e=Capture(r);
        var n=JsonNode.Parse(e.AssessmentBytes.ToArray())!;n["bound"]="0";
        var altered=System.Text.Encoding.UTF8.GetBytes(n.ToJsonString());
        var manifest=JsonNode.Parse(e.ManifestBytes.ToArray())!;manifest["payload"]!["assessmentSha256"]=FactoryProfile.Hash(altered);
        var m=System.Text.Encoding.UTF8.GetBytes(manifest.ToJsonString());
        Assert.Throws<ContractException>(()=>EvidenceRecord.Replay(r,r.Document.Model.TenantId,FactoryProfile.Hash(m),m,
            e.CatalogBytes.ToArray(),e.CapabilitiesBytes.ToArray(),e.SolverResultBytes.ToArray(),altered,e.SettingsBytes.ToArray()));
        var settings=JsonNode.Parse(e.SettingsBytes.ToArray())!;
        var proof=JsonNode.Parse(Convert.FromBase64String(settings["proof"]!.GetValue<string>()))!;proof["receipt"]!["objective"]="0";
        settings["proof"]=Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(proof.ToJsonString()));
        var s=System.Text.Encoding.UTF8.GetBytes(settings.ToJsonString());
        manifest=JsonNode.Parse(e.ManifestBytes.ToArray())!;manifest["payload"]!["settingsSha256"]=FactoryProfile.Hash(s);
        m=System.Text.Encoding.UTF8.GetBytes(manifest.ToJsonString());
        Assert.ThrowsAny<Exception>(()=>EvidenceRecord.Replay(r,r.Document.Model.TenantId,FactoryProfile.Hash(m),m,
            e.CatalogBytes.ToArray(),e.CapabilitiesBytes.ToArray(),e.SolverResultBytes.ToArray(),e.AssessmentBytes.ToArray(),s));
    }
    [Fact]
    public void CancelledCaptureAndConflictingAttemptNeverPublish()
    {
        var r=Register();var e=Capture(r);var t=r.Document.Model.TenantId;
        var store=new SqliteEvidenceStore(EvidencePath,new SqliteModelRegistry(RegistryPath));
        using var cancel=new CancellationTokenSource();cancel.Cancel();
        Assert.Throws<OperationCanceledException>(()=>store.Save(t,e,cancel.Token));
        Assert.Equal(e.EvidenceId,store.Save(t,e).EvidenceId);
        var conflicting=EvidenceRecord.CaptureFactory(r,t,"run1",Invocation(),Proof(r),new(999,null,null));
        Assert.Throws<ContractException>(()=>store.Save(t,conflicting));
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=EvidencePath,Pooling=false}.ToString());db.Open();
        using var q=db.CreateCommand();q.CommandText="SELECT count(*) FROM evidence";Assert.Equal(1L,q.ExecuteScalar());
    }
    public void Dispose()=>dir.Delete(true);
}
