using System.Diagnostics;
using System.Text.Json;
using IndustrialGeneralMath;
using WowDi.Research.Sparse;
internal static class TreeTests
{
    private static LinearModel Model(int seed,int n)
    {
        bool max=seed%2==0;Q sign=max?-1:1;
        var vars=Enumerable.Range(0,n).Select(i=>new Variable("x"+i,0,1,true,sign*Q.Of(1+(i+seed)%5,3))).Append(new("slack",0,1,false,sign*10)).ToArray();
        Q demand=Q.Of(seed%4+1,5);
        return new(max,Q.Of(seed%7-3,7),vars,[new("demand",demand,null,Enumerable.Range(0,n+1).Select(i=>(i,Q.One)).ToArray())]);
    }
    internal static void Run(string[] args)
    {
        if(args is ["tree-directed"]){TreeDirected.Run();return;}
        if(args is ["tree-diagnose",var extendedPath,var cap,var policy,var output])
        {
            var m=DomainAudit.Read(extendedPath,out _);
            try{var (x,y)=MipRecovery.Propose(m.Model);var rec=ExactLinear.Check(m.Model,x,y);var timer=Stopwatch.StartNew();var t=BranchProducer.Produce(m.Model,x,int.Parse(cap),12,policy=="fractional");var z=BranchVerifier.Check(m.Model,x,t);using var f=new FileStream(output,FileMode.CreateNew);JsonSerializer.Serialize(f,new{source=m.SourceSha256,semantic=m.SemanticSha256,x=x.Select(q=>q.ToString()).ToArray(),tree=t,objective=z.ToString()},CertifiedQuotient.Json);Console.WriteLine(JsonSerializer.Serialize(new{nodes=t.Nodes.Length,objective=z.ToString(),seconds=timer.Elapsed.TotalSeconds,proven=true}));}
            catch(Exception e)when(e is ArgumentException or OverflowException or InvalidOperationException or NotSupportedException){Console.WriteLine(JsonSerializer.Serialize(new{proven=false,reason=e.Message}));}
            return;
        }
        if(args is ["tree-diagnose",var sourcePath])
        {
            var m=DomainAudit.Read(sourcePath,out _).Model;
            try{var (x,y)=MipRecovery.Propose(m);var rec=ExactLinear.Check(m,x,y);Console.WriteLine(JsonSerializer.Serialize(new{candidate=rec.Status.ToString(),objective=rec.Objective?.ToString(),bound=rec.Bound?.ToString()}));var t=BranchProducer.Produce(m,x);BranchVerifier.Check(m,x,t);Console.WriteLine(JsonSerializer.Serialize(new{nodes=t.Nodes.Length,proven=true}));}
            catch(Exception e)when(e is ArgumentException or OverflowException or InvalidOperationException or NotSupportedException){Console.WriteLine(JsonSerializer.Serialize(new{proven=false,reason=e.Message}));}
            return;
        }
        if(args is ["tree-replay",var path])
        {
            int n=0;foreach(var line in File.ReadLines(path)){using var doc=JsonDocument.Parse(line);var e=doc.RootElement;IndustrialUnified.Replay(Model(e.GetProperty("seed").GetInt32(),e.GetProperty("n").GetInt32()),e.GetProperty("receipt").Deserialize<ConvergenceReceipt>(CertifiedQuotient.Json)!);n++;}
            Console.WriteLine($"tree_replayed={n}; PASS");return;
        }
        if(args is ["tree-public",var path1,var proof])
        {
            var m=DomainAudit.Read(path1,out var extended);DomainAudit.NativeCrossCheck(path1,m.Model,m.SourceSha256);
            var before=new IndustrialUnified().Decide(m.Model);var timer=Stopwatch.StartNew();var after=new IndustrialUnified(true).Decide(m.Model);
            if(after.Status!="Unsupported")IndustrialUnified.Replay(m.Model,after);
            using var f=new FileStream(proof,FileMode.CreateNew);JsonSerializer.Serialize(f,new{profile="explicit-upper-v1",source=m.SourceSha256,semantic=m.SemanticSha256,receipt=after},CertifiedQuotient.Json);
            Console.WriteLine(JsonSerializer.Serialize(new{before=before.Status,after=after.Status,after.Objective,after.Bound,nodes=after.Components.Sum(c=>c.Tree?.Nodes.Length??0),seconds=timer.Elapsed.TotalSeconds,extended}));return;
        }
        if(args is not ["tree-audit",var dest])throw new ArgumentException("tree command");
        using var f2=new StreamWriter(new FileStream(dest,FileMode.CreateNew));
        int proven=0,old=0,tamper=0,nodeCount=0,maxNodes=0;long bytes=0;
        for(int seed=1;seed<=40;seed++)
        {
            int n=8+seed%17;
            var m=Model(seed,n);var baseline=new IndustrialUnified().Decide(m);var r=new IndustrialUnified(true).Decide(m);
            Q expected=m.Offset+(m.Maximize?m.Variables[..n].Max(v=>v.Cost):m.Variables[..n].Min(v=>v.Cost));
            if(baseline.Status=="ProvenOptimal")old++;
            if(r.Status!="ProvenOptimal"||Q.Parse(r.Objective!)!=expected)throw new Exception("tree oracle "+seed+" "+r.Status);
            var c=r.Components.Single();var tree=c.Tree??throw new Exception("tree missing");
            if(c.Route!="ExactTree"||tree.Nodes.Length>=Math.Pow(2,n))throw new Exception("tree scope");
            IndustrialUnified.Replay(m,r);proven++;nodeCount+=tree.Nodes.Length;maxNodes=Math.Max(maxNodes,tree.Nodes.Length);
            void Reject(BranchNode[] nodes)
            {
                bool refused=false;try{IndustrialUnified.Replay(m,r with{Components=[c with{Tree=new(nodes)}]});}catch(Exception ex)when(ex is InvalidOperationException or ArgumentException or FormatException){refused=true;}
                if(!refused)throw new Exception("tampered tree accepted");tamper++;
            }
            Reject(tree.Nodes[..^1]);Reject(tree.Nodes.Append(tree.Nodes[^1]).ToArray());
            var bad=tree.Nodes.ToArray();bad[0]=bad[0] with{Column=n};Reject(bad);
            bad=tree.Nodes.ToArray();bad[0]=bad[0] with{Cut="1/2"};Reject(bad);
            bad=tree.Nodes.ToArray();bad[0]=bad[0] with{Cut="1"};Reject(bad);
            bad=tree.Nodes.ToArray();int leaf=Array.FindIndex(bad,x=>x.Kind=="bound");bad[leaf]=bad[leaf] with{Kind="infeasible",X=null,Y=["0"]};Reject(bad);
            string json=JsonSerializer.Serialize(new{seed,n,receipt=r},CertifiedQuotient.Json);f2.WriteLine(json);bytes+=System.Text.Encoding.UTF8.GetByteCount(json);
            Console.WriteLine(JsonSerializer.Serialize(new{seed,n,baseline=baseline.Status,after=r.Status,nodes=tree.Nodes.Length,assignments=1L<<n}));
        }
        Console.WriteLine(JsonSerializer.Serialize(new{proven,baselineOptimal=old,tamper,nodeCount,maxNodes,bytes,valid=true}));
    }
}
