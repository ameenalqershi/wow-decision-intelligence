using System.Diagnostics;
using System.Text.Json;
using IndustrialGeneralMath;
using WowDi.Research.Sparse;
internal static class IncrementalTests
{
    private static (LinearModel Prior,LinearModel Next,Q Multiplier,Q PriorOracle,Q NextOracle) Fixture(int seed,int n,int changes,string kind)
    {
        bool max=seed%2==0;Q sign=max?-1:1;int k=n/2;
        var vars=new List<Variable>();var rows=new List<LinearRow>();
        for(int i=0;i<n;i++){vars.Add(new("i"+i,0,1,true,sign*Q.Of(i+1,2*n+2)));vars.Add(new("s"+i,0,1,false,sign*2));rows.Add(new("d"+i,Q.Of(1,2),null,[(2*i,1),(2*i+1,1)]));}
        rows.Add(new("capacity",null,k,Enumerable.Range(0,n).Select(i=>(2*i,Q.One)).ToArray()));
        var original=new LinearModel(max,Q.Of(seed%7-3,11),vars.ToArray(),rows.ToArray());
        var v=vars.ToArray();var r=rows.ToArray();Q offset=original.Offset;
        if(kind=="cost")
        {
            for(int i=0;i<changes;i++)
            {
                int a=2*i,b=2*(k+i);
                (v[a],v[b])=(v[a] with{Cost=v[b].Cost},v[b] with{Cost=v[a].Cost});
            }
            // Add small positive rational increase without changing membership of optimal selection.
            v[2*k]=v[2*k] with{Cost=v[2*k].Cost+sign*Q.Of(1,100*n)};
        }
        else if(kind=="rows")
        {
            // Exchange the economic preference through local demand constraints, not the objective.
            for(int i=0;i<changes;i++){r[i]=r[i] with{Lower=Q.Of(1,100)};r[k+i]=r[k+i] with{Lower=Q.Of(9,10)};}
        }
        else if(kind=="bounds")
        {
            for(int i=0;i<changes;i++){v[2*i]=v[2*i] with{Upper=0};v[2*(k+i)]=v[2*(k+i)] with{Lower=1};}
        }
        else if(kind=="offset")offset+=Q.Of(7,13);
        else if(kind=="capacity")r[n]=r[n] with{Upper=k-1};
        else throw new ArgumentException("fixture kind");
        var next=original with{Variables=v,Rows=r,Offset=offset};
        Q Oracle(LinearModel m)
        {
            Q sum=m.Offset;var gains=new List<Q>();int forced=0;
            for(int i=0;i<n;i++)
            {
                var a=m.Variables[2*i];Q slack=sign*m.Variables[2*i+1].Cost*m.Rows[i].Lower!.Value;
                Q binary=sign*a.Cost;
                if(a.Lower==1){sum+=sign*binary;forced++;}
                else {sum+=sign*slack;if(a.Upper!=0)gains.Add(slack-binary);}
            }
            int cap=(int)m.Rows[n].Upper!.Value.N-forced;
            foreach(Q g in gains.Where(g=>g.Sign>0).OrderByDescending(g=>g).Take(cap))sum-=sign*g;
            return sum;
        }
        Q y=-(1-Q.Of(2*k+1,4*n+4));
        return(original,next,y,Oracle(original),Oracle(next));
    }
    private static ConvergenceReceipt Fresh(LinearModel m,Q y)=>IncrementalLinking.Wrap(m,LinkingProducer.Produce(m,[m.Rows.Length-1],[y]));
    private static void Check(LinearModel m,ConvergenceReceipt r,Q z)
    {
        if(r.Status!="ProvenOptimal"||r.Objective!=z.ToString()||r.Bound!=z.ToString())throw new Exception("revision oracle");
        IndustrialUnified.Replay(m,r);
    }
    internal static void Run(string[] args)
    {
        if(args is ["incremental-replay",var path])
        {
            int n=0;foreach(var line in File.ReadLines(path)){using var doc=JsonDocument.Parse(line);var e=doc.RootElement;var f=Fixture(e.GetProperty("seed").GetInt32(),e.GetProperty("n").GetInt32(),e.GetProperty("changes").GetInt32(),e.GetProperty("kind").GetString()!);IndustrialUnified.Replay(f.Next,e.GetProperty("receipt").Deserialize<ConvergenceReceipt>(CertifiedQuotient.Json)!);n++;}
            Console.WriteLine($"revision_replayed={n}; PASS");return;
        }
        if(args is ["incremental-bench",var countText,var dest])
        {
            int n=int.Parse(countText);var f=Fixture(1,n,1,"cost");
            var old=Fresh(f.Prior,f.Multiplier);Check(f.Prior,old,f.PriorOracle);
            using var output=new StreamWriter(new FileStream(dest,FileMode.CreateNew));
            for(int trial=0;trial<7;trial++)
            {
                double cold=0,warm=0;RevisionResult? rev=null;
                for(int order=0;order<2;order++)
                {
                    bool isWarm=(trial+order)%2==0;
                    var t=Stopwatch.StartNew();
                    if(isWarm){rev=IncrementalLinking.Revise(f.Prior,old,f.Next,false);Check(f.Next,rev.Receipt,f.NextOracle);warm=t.Elapsed.TotalMilliseconds;}
                    else{var fresh=Fresh(f.Next,f.Multiplier);Check(f.Next,fresh,f.NextOracle);cold=t.Elapsed.TotalMilliseconds;}
                }
                if(rev is null||rev.Reused!=n-2||rev.Solved!=2||rev.Fallback)throw new Exception("bench reuse");
                string json=JsonSerializer.Serialize(new{trial,n,coldMs=cold,warmMs=warm,reused=rev.Reused,solved=rev.Solved,objective=rev.Receipt.Objective});
                output.WriteLine(json);Console.WriteLine(json);
            }
            return;
        }
        if(args is not ["incremental-audit",var outputPath])throw new ArgumentException("incremental command");
        int valid=0,changed=0,reused=0,solved=0,mutations=0,fall=0;
        using var writer=new StreamWriter(new FileStream(outputPath,FileMode.CreateNew));
        for(int seed=1;seed<=48;seed++)
        {
            int n=12+2*(seed%5),changes=1+seed%3;string kind=new[]{"cost","rows","bounds","offset"}[seed%4];
            var f=Fixture(seed,n,changes,kind);
            var prior=Fresh(f.Prior,f.Multiplier);Check(f.Prior,prior,f.PriorOracle);
            var inc=IncrementalLinking.Revise(f.Prior,prior,f.Next,false);var cold=Fresh(f.Next,f.Multiplier);
            Check(f.Next,inc.Receipt,f.NextOracle);Check(f.Next,cold,f.NextOracle);
            if(inc.Fallback||inc.Reused+inc.Solved!=n||inc.Solved!=(kind=="offset"?0:2*changes))throw new Exception("reuse scope "+kind);
            if(kind!="offset"&&prior.Linking!.X.SequenceEqual(inc.Receipt.Linking!.X))throw new Exception("unchanged primal");
            if(!prior.Linking!.X.SequenceEqual(inc.Receipt.Linking!.X))changed++;
            valid++;reused+=inc.Reused;solved+=inc.Solved;
            void Reject(Action a){bool no=false;try{a();}catch(Exception e)when(e is ArgumentException or InvalidOperationException or NotSupportedException or FormatException){no=true;}if(!no)throw new Exception("revision mutation");mutations++;}
            Reject(()=>IndustrialUnified.Replay(f.Next,prior));
            Reject(()=>IncrementalLinking.Revise(f.Prior,prior with{Bound="999"},f.Next));
            if(kind!="offset")
            {
                var p=inc.Receipt.Linking!;var b=p.Blocks.ToArray();
                int i=Array.FindIndex(b,z=>!prior.Linking.Blocks.Any(o=>o.Proof.Digest==z.Proof.Digest));
                b[i]=b[i] with{Proof=prior.Linking.Blocks[i].Proof};
                Reject(()=>IndustrialUnified.Replay(f.Next,inc.Receipt with{Linking=p with{Blocks=b}}));
            }
            writer.WriteLine(JsonSerializer.Serialize(new{seed,n,changes,kind,receipt=inc.Receipt},CertifiedQuotient.Json));
        }
        for(int seed=1;seed<=8;seed++)
        {
            var f=Fixture(seed,12,1,"capacity");var prior=Fresh(f.Prior,f.Multiplier);
            var r=IncrementalLinking.Revise(f.Prior,prior,f.Next,true);Check(f.Next,r.Receipt,f.NextOracle);
            if(!r.Fallback)throw new Exception("expected fallback");fall++;
        }
        Console.WriteLine(JsonSerializer.Serialize(new{valid,changed,reused,solved,mutations,fall,passed=true}));
    }
}
