using System.Text.Json;
using IndustrialGeneralMath;
using WowDi.Research.Sparse;
internal static class UnifiedTests
{
    private static readonly JsonSerializerOptions Json=CertifiedQuotient.Json;
    private static LinearModel Fixture(int seed,bool max=false)
    {
        var rng=new Random(seed);
        int n=4;var vars=new List<Variable>();
        for(int i=0;i<n;i++)vars.Add(new("x"+i,0,1,true,rng.Next(-7,8)));
        int a=rng.Next(1,8),b=a+rng.Next(1,6);
        Q demand=Q.Of(rng.Next(1,19),3);
        vars.Add(new("a",0,demand,false,a));vars.Add(new("b",0,demand,false,b));
        return new(max,Q.Of(seed%5-2,7),vars.ToArray(),[new("choose",2,2,Enumerable.Range(0,n).Select(i=>(i,Q.One)).ToArray()),new("demand",demand,demand,[(4,1),(5,1)])]);
    }
    private static Q Oracle(LinearModel m)
    {
        // Enumerate all binary assignments and the two endpoint optima of the 1D continuous segment.
        Q? best=null;for(int bits=0;bits<16;bits++)
        {
            if(System.Numerics.BitOperations.PopCount((uint)bits)!=2)continue;
            Q b=m.Offset;
            for(int j=0;j<4;j++)if((bits&(1<<j))!=0)b+=m.Variables[j].Cost;
            Q d=m.Rows[1].Lower!.Value;
            foreach(Q z in new[]{b+d*m.Variables[4].Cost,b+d*m.Variables[5].Cost})
                if(best is null||(m.Maximize?z>best:z<best))best=z;
        }
        return best!.Value;
    }
    internal static void Run(string[] args)
    {
        if(args is ["replay",var path])
        {
            int count=0;
            foreach(var line in File.ReadLines(path))
            {
                using var d=JsonDocument.Parse(line);int seed=d.RootElement.GetProperty("seed").GetInt32();
                bool max=d.RootElement.GetProperty("max").GetBoolean();
                var receipt=d.RootElement.GetProperty("receipt").Deserialize<ConvergenceReceipt>(Json)!;
                IndustrialUnified.Replay(Fixture(seed,max),receipt);count++;
            }
            Console.WriteLine($"independent_process_replay={count}; PASS");return;
        }
        if(args is ["public",var input])
        {
            var source=StrictMps.Read(input);var r=new IndustrialUnified().Decide(source.Model);
            if(r.Status!="Unsupported")IndustrialUnified.Replay(source.Model,r);
            Console.WriteLine(JsonSerializer.Serialize(new {source.SourceSha256,r.Status,r.Objective,r.Bound,routes=r.Components.Select(c=>c.Route)}));return;
        }
        if(args is not ["audit",var output])throw new ArgumentException("audit output");
        int checks=0,hybrid=0,reuses=0,oldMatches=0;
        void Need(bool ok,string why){if(!ok)throw new Exception(why);checks++;}
        void Reject(Action act,string name){bool refused=false;try{act();}catch(InvalidOperationException){refused=true;}catch(ArgumentException){refused=true;}catch(FormatException){refused=true;}Need(refused,name);}
        using var f=new StreamWriter(new FileStream(output,FileMode.CreateNew));
        for(int seed=1;seed<=120;seed++)
        {
            bool max=seed%2==0;var m=Fixture(seed,max);var session=new IndustrialUnified();
            var r=session.Decide(m);
            Need(r.Status=="ProvenOptimal"&&Q.Parse(r.Objective!)==Oracle(m)&&r.Bound==r.Objective,"oracle");
            Need(r.Components.Any(c=>c.Route=="UADIE")&&r.Components.Any(c=>c.Route=="ExactLP"),"actual hybrid");hybrid++;
            IndustrialUnified.Replay(m,r);
            f.WriteLine(JsonSerializer.Serialize(new{seed,max,receipt=r},Json));
            var same=session.Decide(m);Need(same.Reused==2&&same.Objective==r.Objective,"cache replay");reuses+=same.Reused;
            var rev=m with{Variables=m.Variables.Select((v,j)=>j==0?v with{Cost=v.Cost+1}:v).ToArray()};
            var rr=session.Decide(rev);Need(rr.Reused==1&&rr.Status=="ProvenOptimal"&&Q.Parse(rr.Objective!)==Oracle(rev),"revision");
            IndustrialUnified.Replay(rev,rr);reuses+=rr.Reused;
            Reject(()=>IndustrialUnified.Replay(rev,r),"stale proof");
            var oldOnly=new LinearModel(m.Maximize,m.Offset,m.Variables[..4],[m.Rows[0]]);
            var oldBefore=new IndustrialUnified().Decide(oldOnly,true);var oldAfter=session.Decide(oldOnly);
            Need(oldBefore.Status=="ProvenOptimal"&&oldAfter.Status==oldBefore.Status&&oldAfter.Objective==oldBefore.Objective&&oldAfter.Components.All(c=>c.Route=="UADIE"),"legacy parity");oldMatches++;
            Need(new IndustrialUnified().Decide(m,true).Status=="Unsupported","old profile");
            var parts=r.Components.ToArray();parts[0]=parts[0] with{Columns=parts[0].Columns.Reverse().ToArray()};
            Reject(()=>IndustrialUnified.Replay(m,r with{Components=parts}),"mapping tamper");
            Reject(()=>IndustrialUnified.Replay(m,r with{Components=r.Components[..1]}),"missing proof");
            Reject(()=>IndustrialUnified.Replay(m,r with{Objective=(Q.Parse(r.Objective!)+Q.One).ToString()}),"value tamper");
            var coupled=m with{Rows=m.Rows.Append(new LinearRow("link",null,Q.Of(1,2),[(0,1),(4,1)])).ToArray()};
            var cr=session.Decide(coupled);
            Need(cr.Status=="Unsupported"||cr.Components.Length==1,"coupling not split");
            if(cr.Status!="Unsupported")IndustrialUnified.Replay(coupled,cr);
        }
        f.Flush();Console.WriteLine(JsonSerializer.Serialize(new{checks,hybrid,oldMatches,reuses,seedCount=120,valid=true}));
    }
}
