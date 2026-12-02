using System.Text.Json;
using System.Text.Json.Nodes;
using WowDi.Research.Decomposition;
using WowDi.Research.Engine;
using WowDi.Research.Families;
using WowDi.Research.Sparse;
using Xunit;

namespace WowDi.Research.Engine.Tests;

/// <summary>Phase 8: plans AND bounds survive a worker failure. A recovered bound is used only after its certificate is
/// re-checked independently against the current model; entries of another model, forged values or edited certificates
/// are ignored.</summary>
[Collection("isolation")]
public sealed class RecoveryCertificateTests:IDisposable
{
    private readonly string _store=Path.Combine(Path.GetTempPath(),"wowdi-rc-"+Guid.NewGuid().ToString("N")[..8]);
    private static WorkerLauncher Launcher=>WorkerLauncher.ForDll(Path.Combine(AppContext.BaseDirectory,"wowdi-engine.dll"));
    private static readonly IsolationLimits Fast=new(GraceSeconds:2,HeartbeatTimeoutSeconds:5,FallbackBudgetSeconds:2,AllowFaultInjection:true,StallSeconds:30);
    private readonly StandaloneEngine _e=new(Path.Combine(Path.GetTempPath(),"wowdi-rc-unused"));
    public void Dispose(){try{Directory.Delete(_store,true);}catch(IOException){}}

    [Theory]
    [InlineData("jobshop")][InlineData("flowshop")][InlineData("roster")][InlineData("flexible-jobshop")][InlineData("factory")][InlineData("lot-sizing")]
    public void A_killed_worker_keeps_its_verified_plan_and_its_re_checked_bound(string family)
    {
        // the worker finishes all work (incl. the bound), then hangs before reporting: it is killed at the deadline
        using var s=new Supervisor(_store,Launcher,Fast);
        var req=Samples.Make(family,"rc-"+family,8,budget:4);
        var d=s.Decide(Samples.Bytes(req),"hang-before-result");
        Assert.Equal("killed-deadline",d.Workers[0].Outcome);
        Assert.Equal("recovered journaled incumbent",d.Resolution);
        Assert.NotNull(d.Result.Bound);Assert.Contains("re-checked",d.Result.BoundMethod);
        Assert.True(d.Result.Verdict is Verdict.CertifiedGap or Verdict.ProvenOptimal,d.Result.Recommendation);
        Assert.Empty(IsolationStress.Check(_e,_store,req,d));
    }

    [Fact]
    public void Edited_or_inflated_certificates_are_rejected()
    {
        // factory: run the handler in-process with a journal to obtain a genuine certificate
        var req=Samples.Make("factory","cert",3,budget:3);var path=Path.Combine(_store,"j.jsonl");Directory.CreateDirectory(_store);
        var w=new JournalWriter(path,Fingerprint.Of(req));Incumbent.Attach(w);
        try{_e.Execute(req,false,(_,_)=>{});}finally{Incumbent.Attach(null);}
        var b=JournalWriter.ReadDetailed(path).Entries.Single(e=>e.Kind=="bound");
        var h=(IRecoverableHandler)_e.Handler("factory")!;
        Assert.True(h.CheckBound(req.Data,b.Stage,b.Claimed,b.Plan));
        Assert.False(h.CheckBound(req.Data,b.Stage,b.Claimed+1_000_000,b.Plan));                       // inflated value
        Assert.False(h.CheckBound(req.Data,"some other method",b.Claimed,b.Plan));                     // unknown method
        Assert.False(h.CheckBound(req.Data,b.Stage,b.Claimed,null));                                   // missing certificate
        var n=JsonNode.Parse(b.Plan.GetRawText())!;
        if(n["cuts"]!.AsArray().Count>0)
        {   // a forged "cut" (coefficient changed) is not an (l,S) inequality of these data
            var forged=JsonNode.Parse(b.Plan.GetRawText())!;var v=forged["cuts"]![0]!["vals"]!.AsArray();v[0]=2;
            Assert.False(h.CheckBound(req.Data,b.Stage,b.Claimed,JsonSerializer.SerializeToElement(forged)));
        }
        var shortDuals=JsonNode.Parse(b.Plan.GetRawText())!;shortDuals["duals"]!.AsArray().RemoveAt(0);   // incomplete certificate
        Assert.False(h.CheckBound(req.Data,b.Stage,b.Claimed,JsonSerializer.SerializeToElement(shortDuals)));
        // simple bounds are recomputed: a value above the recomputed bound is rejected
        var js=Samples.Make("jobshop","jb",2);var hj=(IRecoverableHandler)_e.Handler("jobshop")!;
        var lb=JobShopLb(js);
        Assert.True(hj.CheckBound(js.Data,"one-machine preemptive bound",lb,null));Assert.False(hj.CheckBound(js.Data,"one-machine preemptive bound",lb+1,null));
    }
    private static long JobShopLb(DecisionRequest r)
    {
        var d=r.Data;var jobs=d.GetProperty("jobs").GetInt32();var m=d.GetProperty("machines").GetInt32();
        return JobShopVerifier.LowerBound(new JobShop{Name="x",Jobs=jobs,Machines=m,Route=d.GetProperty("route").Deserialize<int[][]>()!,Dur=d.GetProperty("duration").Deserialize<int[][]>()!});
    }

    [Fact]
    public void Journal_entries_of_another_model_are_never_reused()
    {
        // request A runs and is killed after its work; its journal is planted into request B (different data)
        using var s=new Supervisor(_store,Launcher,Fast);
        var a=Samples.Make("jobshop","model-a",1,budget:3);s.Decide(Samples.Bytes(a),"hang-before-result");
        var b=Samples.Make("jobshop","model-b",2,budget:3);var bDir=Path.Combine(_store,"model-b");Directory.CreateDirectory(Path.Combine(bDir,"main"));
        File.WriteAllBytes(Path.Combine(bDir,"request.json"),Samples.Bytes(b));
        File.Copy(Path.Combine(_store,"model-a","main","journal.jsonl"),Path.Combine(bDir,"main","journal.jsonl"));
        var rec=Assert.Single(s.RecoverIncomplete());
        Assert.Equal("model-b",rec.RequestId);Assert.Equal(Verdict.NoSolutionWithinResources,rec.Verdict);Assert.Null(rec.Objective);
    }

    [Fact]
    public void Clst_multipliers_are_the_certificate_and_tampering_is_rejected()
    {
        var req=Samples.Make("lot-sizing","clst",5,budget:3);var path=Path.Combine(_store,"c.jsonl");Directory.CreateDirectory(_store);
        var w=new JournalWriter(path,Fingerprint.Of(req));Incumbent.Attach(w);
        try{_e.Execute(req,false,(_,_)=>{});}finally{Incumbent.Attach(null);}
        var b=JournalWriter.ReadDetailed(path).Entries.Single(e=>e.Kind=="bound");
        var h=(IRecoverableHandler)_e.Handler("lot-sizing")!;
        Assert.True(h.CheckBound(req.Data,b.Stage,b.Claimed,b.Plan));
        Assert.False(h.CheckBound(req.Data,b.Stage,b.Claimed+1_000_000,b.Plan));                       // inflated
        var neg=JsonNode.Parse(b.Plan.GetRawText())!;neg["lambda"]![0]![0]=-1;                          // negative multiplier: not a valid dual
        Assert.False(h.CheckBound(req.Data,b.Stage,b.Claimed,JsonSerializer.SerializeToElement(neg)));
        var shortL=JsonNode.Parse(b.Plan.GetRawText())!;shortL["lambda"]!.AsArray().RemoveAt(0);            // incomplete certificate
        Assert.False(h.CheckBound(req.Data,b.Stage,b.Claimed,JsonSerializer.SerializeToElement(shortL)));
        // another model: the bound is RECOMPUTED on that model's data (any lambda >= 0 gives a valid bound there), so the
        // check accepts exactly when the value does not exceed that recomputed bound; swapping models in the journal is
        // stopped earlier by the fingerprint (Journal_entries_of_another_model_are_never_reused)
        var other=Samples.Make("lot-sizing","clst2",6,budget:3);
        var od=other.Data;var mo=new WowDi.Research.Decomposition.LotSizingData{P=od.GetProperty("products").GetInt32(),T=od.GetProperty("periods").GetInt32(),R=od.GetProperty("resources").GetInt32(),
            D=M2(od,"demand"),Unit=M2(od,"unitCost"),Hold=M2(od,"holding"),Setup=M2(od,"setupCost"),A=M2(od,"usage"),B=M2(od,"setupUsage"),Cap=M2(od,"capacity")};
        var rows=b.Plan.GetProperty("lambda").Deserialize<long[][]>()!;var den=b.Plan.GetProperty("denominator").GetInt64();
        bool sameShape=rows.Length==mo.R&&rows.All(r=>r.Length==mo.T);
        bool expected=false;
        if(sameShape){var lam=new long[mo.R,mo.T];for(int k=0;k<mo.R;k++)for(int t=0;t<mo.T;t++)lam[k,t]=rows[k][t];
            expected=WowDi.Research.Decomposition.LagrangianLotSizing.BoundFromMultipliers(mo,lam,den) is {} num&&b.Claimed<=(long)Q.Of(num,den).Ceiling();}
        Assert.Equal(expected,h.CheckBound(od,b.Stage,b.Claimed,b.Plan));
    }
    private static long[,] M2(JsonElement d,string name){var a=d.GetProperty(name).Deserialize<long[][]>()!;var r=new long[a.Length,a[0].Length];for(int i=0;i<a.Length;i++)for(int j=0;j<a[0].Length;j++)r[i,j]=a[i][j];return r;}
}
