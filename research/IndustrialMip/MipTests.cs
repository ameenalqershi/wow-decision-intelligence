using System.Text.Json;
using IndustrialGeneralMath;
using WowDi.Research.Sparse;
internal static class MipTests
{
    private static LinearModel Fixture(int k,bool max)=>new(max,Q.Of(k%5,7),[new("x",0,1,true,max?3:-3),new("y",0,2,false,max?-4:4)],
        [new("link",null,Q.Of(1,2),[(0,1),(1,-1)])]);
    internal static void Run(string[] args)
    {
        if(args is ["mip-replay",var sourcePath,var expectedSource,var proofPath])
        {
            if(new FileInfo(proofPath).Length>32*1024*1024)throw new NotSupportedException("proof byte limit");
            var s=StrictMps.Read(sourcePath);
            using var d=JsonDocument.Parse(File.ReadAllBytes(proofPath));var e=d.RootElement;
            if(s.SourceSha256!=expectedSource||e.GetProperty("source").GetString()!=expectedSource||e.GetProperty("semantic").GetString()!=s.SemanticSha256)throw new InvalidOperationException("source binding");
            var receipt=e.GetProperty("receipt").Deserialize<ConvergenceReceipt>(CertifiedQuotient.Json)!;
            IndustrialUnified.Replay(s.Model,receipt);
            Console.WriteLine(JsonSerializer.Serialize(new{receipt.Status,receipt.Objective,receipt.Bound,replay=true,searchInvoked=false}));return;
        }
        if(args is ["mip-audit-replay",var evidence])
        {
            int count=0;
            foreach(var line in File.ReadLines(evidence))
            {
                using var d=JsonDocument.Parse(line);var e=d.RootElement;
                var m=Fixture(e.GetProperty("k").GetInt32(),e.GetProperty("max").GetBoolean());
                IndustrialUnified.Replay(m,e.GetProperty("receipt").Deserialize<ConvergenceReceipt>(CertifiedQuotient.Json)!);count++;
            }
            Console.WriteLine($"finite_MIP_replayed={count}; PASS");return;
        }
        if(args is ["mip-diverse"])
        {
            var rng=new Random(20261130);int count=0,finite=0;
            for(int seed=0;seed<40;seed++)
            {
                bool max=seed%2==0;
                int a=rng.Next(1,4),b=rng.Next(1,4),u=rng.Next(1,4),v=rng.Next(1,4);
                Q c=Q.Of(rng.Next(-12,13),3),d=Q.Of(rng.Next(-12,13),5),penalty=Q.Of(rng.Next(1,7),2),cap=Q.Of(rng.Next(1,9),2);
                var m=new LinearModel(max,Q.Of(seed%7-3,7),[new("i",-1,u,true,c),new("j",0,v,true,d),new("s",0,100,false,max?-penalty:penalty)],
                    [new("capacity",null,cap,[(0,a),(1,b),(2,-1)])]);
                Q? best=null;
                for(int i=-1;i<=u;i++)for(int j=0;j<=v;j++)
                {
                    Q slack=Q.Max(0,Q.Of(a*i+b*j)-cap);Q z=m.Offset+c*i+d*j+(max?-penalty:penalty)*slack;
                    if(best is null||(max?z>best:z<best))best=z;
                }
                var r=new IndustrialUnified().Decide(m);
                if(r.Status!="ProvenOptimal"||Q.Parse(r.Objective!)!=best)throw new Exception("diverse oracle "+seed);
                IndustrialUnified.Replay(m,r);count++;if(r.Components.Any(x=>x.Route=="ExactMIP"))finite++;
            }
            Console.WriteLine(JsonSerializer.Serialize(new{diverse=count,finiteProof=finite,valid=true}));return;
        }
        if(args is ["mip-public",var source,var dest])
        {
            var s=StrictMps.Read(source);if(!s.Model.Variables.Any(v=>v.Integer))throw new NotSupportedException("not MIP");
            var r=new IndustrialUnified().Decide(s.Model);
            if(r.Status!="Unsupported")IndustrialUnified.Replay(s.Model,r);
            using var f=new FileStream(dest,FileMode.CreateNew);
            JsonSerializer.Serialize(f,new {source=s.SourceSha256,semantic=s.SemanticSha256,receipt=r},CertifiedQuotient.Json);
            Console.WriteLine(JsonSerializer.Serialize(new{status=r.Status,objective=r.Objective,bound=r.Bound,variables=s.Model.Variables.Length,integer=s.Model.Variables.Count(v=>v.Integer)}));
            return;
        }
        if(args is ["mip-audit",var path])
        {
            using var f=new StreamWriter(new FileStream(path,FileMode.CreateNew));
            int n=0,optimal=0,gap=0;
            for(int k=1;k<=60;k++)
            {
                bool max=k%2==0;
                // x integer, y continuous; fractional relaxation of x=1/2 gives strictly better objective.
                var m=Fixture(k,max);
                var r=new IndustrialUnified().Decide(m);
                Q exact=m.Offset; // x=0,y=0 or x=1,y=1/2; latter wins by 1 in correct direction.
                exact+=max?Q.One:-Q.One;
                if(r.Status!="ProvenOptimal"||Q.Parse(r.Objective!)!=exact)throw new Exception("coupled witness mismatch");
                if(r.Status=="ProvenOptimal")optimal++;else gap++;
                IndustrialUnified.Replay(m,r);n++;
                var c=r.Components.Single();if(c.Route!="ExactMIP"||c.Finite is null)throw new Exception("finite route");
                void Reject(ConvergenceReceipt bad){bool rejected=false;try{IndustrialUnified.Replay(m,bad);}catch(InvalidOperationException){rejected=true;}if(!rejected)throw new Exception("tamper accepted");}
                Reject(r with{Components=[c with{Finite=c.Finite with{Leaves=c.Finite.Leaves[..1]}}]});
                Reject(r with{Components=[c with{Finite=c.Finite with{Leaves=c.Finite.Leaves.Reverse().ToArray()}}]});
                Reject(r with{Bound=(exact+Q.One).ToString()});
                f.WriteLine(JsonSerializer.Serialize(new{k,max,receipt=r},CertifiedQuotient.Json));
            }
            Console.WriteLine(JsonSerializer.Serialize(new{n,optimal,gap,tamper=3*n,valid=true}));return;
        }
        throw new ArgumentException("MIP command");
    }
}
