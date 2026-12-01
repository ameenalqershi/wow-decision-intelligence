using System.Diagnostics;
using System.Text.Json;
using IndustrialGeneralMath;
using WowDi.Research.Sparse;
internal static class LinkingTests
{
    // Choose K blocks with the greatest integer gain; analytical oracle independent from solver and proof.
    private static (LinearModel M,Q Lambda,Q Oracle,Q[] X) Fixture(int seed,int n,bool two=false)
    {
        bool max=seed%2==0;Q sign=max?-1:1;int k=n/2;
        var vars=new List<Variable>();var rows=new List<LinearRow>();
        var costs=Enumerable.Range(0,n).Select(i=>Q.Of(1+(i*7+seed)%n,2*n+2)).ToArray();
        // break ties by index, ensure exact known split at half of the unique sequence
        costs=Enumerable.Range(0,n).Select(i=>Q.Of(i+1,2*n+2)).ToArray();
        var x=new Q[2*n];Q z=Q.Of(seed%7-3,11);
        for(int i=0;i<n;i++)
        {
            vars.Add(new("choose"+i,0,1,true,sign*costs[i]));vars.Add(new("slack"+i,0,1,false,sign*2));
            rows.Add(new("demand"+i,Q.Of(1,2),null,[(2*i,1),(2*i+1,1)]));
            x[2*i]=i<k?1:0;x[2*i+1]=i<k?0:Q.Of(1,2);z+=sign*(i<k?costs[i]:Q.One);
        }
        rows.Add(new("capacity",null,k,Enumerable.Range(0,n).Select(i=>(2*i,Q.One)).ToArray()));
        if(two)rows.Add(new("slackcap",null,Q.Of(n-k,2),Enumerable.Range(0,n).Select(i=>(2*i+1,Q.One)).ToArray()));
        Q lambda=-(1-(costs[k-1]+costs[k])/2);
        return(new(max,Q.Of(seed%7-3,11),vars.ToArray(),rows.ToArray()),lambda,z,x);
    }
    private static ConvergenceReceipt Wrap(LinearModel m,LinkingReceipt p)
    {
        var(z,b)=LinkingVerifier.Check(m,p);
        return new(StrictMps.SemanticHash(m),z==b?"ProvenOptimal":"CertifiedGap",z.ToString(),b.ToString(),[],0,p);
    }
    internal static void Run(string[] args)
    {
        if(args is ["link-directed"]){LinkingDirected.Run();return;}
        if(args is ["link-auto-directed"])
        {
            int passed=0;
            for(int seed=1;seed<=24;seed++)
            {
                var(m,_,oracle,_)=Fixture(seed,8+seed%5);int i=m.Rows.Length-1;var row=m.Rows[i];var rows=m.Rows.ToArray();
                if(seed%2==0)rows[i]=row with{Lower=-row.Upper!.Value,Upper=null,Terms=row.Terms.Select(t=>(t.Column,-t.Value)).ToArray()};
                else rows[i]=row with{Lower=row.Upper};
                m=m with{Rows=rows};
                var r=new IndustrialUnified(linkingEnabled:true).Decide(m);
                if(r.Linking is null||r.Status!="ProvenOptimal"||ExactToken.Parse(r.Objective!,true)!=oracle)throw new Exception("signed automatic oracle");IndustrialUnified.Replay(m,r);passed++;
            }
            Console.WriteLine(JsonSerializer.Serialize(new{passed,valid=true}));return;
        }
        if(args is ["link-auto-scale",var countText,var outputPath])
        {
            int n=int.Parse(countText);var(m,_,z,_)=Fixture(1,n);var timer=Stopwatch.StartNew();var r=new IndustrialUnified(linkingEnabled:true).Decide(m);
            if(r.Linking is null||r.Status!="ProvenOptimal"||ExactToken.Parse(r.Objective!,true)!=z)throw new Exception("auto scale oracle");
            IndustrialUnified.Replay(m,r);using var f=new StreamWriter(new FileStream(outputPath,FileMode.CreateNew));f.WriteLine(JsonSerializer.Serialize(new{seed=1,n,two=false,receipt=r},CertifiedQuotient.Json));
            Console.WriteLine(JsonSerializer.Serialize(new{n,variables=m.Variables.Length,rows=m.Rows.Length,nnz=m.Rows.Sum(r=>r.Terms.Length),r.Status,r.Objective,r.Bound,blocks=r.Linking.Blocks.Length,seconds=timer.Elapsed.TotalSeconds}));return;
        }
        if(args is ["link-replay",var path])
        {
            int count=0;foreach(var line in File.ReadLines(path)){using var doc=JsonDocument.Parse(line);var e=doc.RootElement;var (m,_,_,_)=Fixture(e.GetProperty("seed").GetInt32(),e.GetProperty("n").GetInt32(),e.GetProperty("two").GetBoolean());IndustrialUnified.Replay(m,e.GetProperty("receipt").Deserialize<ConvergenceReceipt>(CertifiedQuotient.Json)!);count++;}
            Console.WriteLine($"link_replayed={count}; PASS");return;
        }
        if(args is ["link-scale",var number,var dest])
        {
            int n=int.Parse(number);var(m,y,z,_)=Fixture(1,n);
            var timer=Stopwatch.StartNew();var p=LinkingProducer.Produce(m,[n],[y]);var r=Wrap(m,p);if(r.Status!="ProvenOptimal"||ExactToken.Parse(r.Objective!,true)!=z)throw new Exception("scale oracle");
            IndustrialUnified.Replay(m,r);using var f=new StreamWriter(new FileStream(dest,FileMode.CreateNew));f.WriteLine(JsonSerializer.Serialize(new{seed=1,n,two=false,receipt=r},CertifiedQuotient.Json));
            Console.WriteLine(JsonSerializer.Serialize(new{n,variables=m.Variables.Length,rows=m.Rows.Length,nnz=m.Rows.Sum(r=>r.Terms.Length),r.Status,r.Objective,r.Bound,blocks=p.Blocks.Length,seconds=timer.Elapsed.TotalSeconds}));return;
        }
        if(args is not ["link-audit",var output])throw new ArgumentException("link command");
        using var writer=new StreamWriter(new FileStream(output,FileMode.CreateNew));
        int proven=0,tamper=0,baselineOptimal=0,gaps=0,twoCount=0,discovered=0,automatic=0;
        for(int seed=1;seed<=48;seed++)
        {
            int n=8+seed%9;bool two=seed%3==0;
            var(m,y,oracle,x)=Fixture(seed,n,two);
            var rows=two?new[]{n,n+1}:new[]{n};var ys=two?new[]{y-Q.Of(1,8),Q.Of(-1,4)}:new[]{y};
            if(!two&&LinkingProducer.Discover(m).SequenceEqual(rows))
            {
                discovered++;
                var auto=new IndustrialUnified(linkingEnabled:true).Decide(m);
                if(auto.Linking is null||auto.Status!="ProvenOptimal"||ExactToken.Parse(auto.Objective!,true)!=oracle)throw new Exception("automatic linking");
                IndustrialUnified.Replay(m,auto);automatic++;
            }
            var p=LinkingProducer.Produce(m,rows,ys);var r=Wrap(m,p);
            if(r.Status!="ProvenOptimal"||ExactToken.Parse(r.Objective!,true)!=oracle)throw new Exception("link oracle");
            IndustrialUnified.Replay(m,r);proven++;if(two)twoCount++;
            if(seed<=12){var b=new IndustrialUnified().Decide(m);if(b.Status=="ProvenOptimal")baselineOptimal++;}
            var weak=LinkingProducer.Produce(m,rows,ys.Select(_=>Q.Zero).ToArray(),x);var w=Wrap(m,weak);
            if(w.Status!="CertifiedGap")throw new Exception("zero multiplier ablation");gaps++;
            void Reject(LinkingReceipt bad)
            {
                bool refused=false;try{IndustrialUnified.Replay(m,r with{Linking=bad});}catch(Exception ex)when(ex is ArgumentException or InvalidOperationException or FormatException or NotSupportedException){refused=true;}
                if(!refused)throw new Exception("tampered linking proof accepted");tamper++;
            }
            Reject(p with{Blocks=p.Blocks[..^1]});
            Reject(p with{Blocks=p.Blocks.Append(p.Blocks[0]).ToArray()});
            Reject(p with{Multipliers=ys.Select(_=>"1").ToArray()}); // upper-only rows: wrong sign
            Reject(p with{X=Enumerable.Repeat("0",m.Variables.Length).ToArray()});
            Reject(p with{Blocks=p.Blocks.Select((b,i)=>i==0?b with{Rows=[]}:b).ToArray()});
            Reject(p with{Blocks=p.Blocks.Select((b,i)=>i==0?b with{Proof=b.Proof with{Bound="9999"}}:b).ToArray()});
            writer.WriteLine(JsonSerializer.Serialize(new{seed,n,two,receipt=r},CertifiedQuotient.Json));
        }
        Console.WriteLine(JsonSerializer.Serialize(new{proven,tamper,baselineOptimal,baselineCases=12,gaps,twoCount,discovered,automatic,valid=true}));
    }
}
