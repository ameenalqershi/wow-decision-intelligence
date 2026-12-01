using System.Diagnostics;
using System.Text.Json;
using IndustrialGeneralMath;
using WowDi.Research.Sparse;
internal static class FactoryTests
{
    private static FactoryInput Fixture(int seed,int n)
    {
        var random=new Random(seed+9712);
        var p=Enumerable.Range(0,n).Select(i=>new FactoryProduct("p"+i,random.Next(1,4),random.Next(1,4),5,5,3,
            random.Next(5,15),random.Next(5,15),random.Next(8,19),random.Next(8,19),random.Next(0,5),
            random.Next(1,5),random.Next(1,5),random.Next(1,5),random.Next(1,5),random.Next(1,5),random.Next(1,5))).ToArray();
        int Limit(Func<FactoryProduct,int> g)=>p.Sum(g)*3/5;
        return new(p,new(Limit(x=>x.Labor1),Limit(x=>x.Energy1),Limit(x=>x.Material1),Limit(x=>x.Labor2),Limit(x=>x.Energy2),Limit(x=>x.Material2),(p.Sum(x=>x.BatchCost1+x.BatchCost2))*2/5));
    }
    private static FactoryInput Revise(FactoryInput f,int kind)
    {
        var p=f.Products.ToArray();var lim=f.Limits;
        if(kind==0)p[0]=p[0] with{Demand2=p[0].Demand2+1};
        if(kind==1)p[0]=p[0] with{OutsourceCost1=p[0].OutsourceCost1+8};
        if(kind==2)lim=lim with{E1=lim.E1/2,L2=lim.L2/2};
        if(kind==3)lim=lim with{Budget=lim.Budget/2};
        return new(p,lim);
    }
    internal static void Run(string[] args)
    {
        if(args is ["factory-request",var inputPath]){FactoryPreview.Run(inputPath);return;}
        if(args is ["factory-replay",var path])
        {
            int n=0;foreach(string line in File.ReadLines(path)){using var doc=JsonDocument.Parse(line);var e=doc.RootElement;var f=e.GetProperty("input").Deserialize<FactoryInput>(CertifiedQuotient.Json)!;var r=e.GetProperty("receipt").Deserialize<FactoryReceipt>(CertifiedQuotient.Json)!;FactoryVerifier.Replay(f,r);n++;}
            Console.WriteLine($"factory_replayed={n}; PASS");return;
        }
        if(args is ["factory-scale",var nText,var dest])
        {
            int n=int.Parse(nText);var f=Fixture(111,n);var t=Stopwatch.StartNew();var r=FactoryProducer.Solve(f);double solve=t.Elapsed.TotalMilliseconds;t.Restart();FactoryVerifier.Replay(f,r);double verify=t.Elapsed.TotalMilliseconds;
            using var stream=new StreamWriter(new FileStream(dest,FileMode.CreateNew));stream.WriteLine(JsonSerializer.Serialize(new{input=f,receipt=r},CertifiedQuotient.Json));
            Console.WriteLine(JsonSerializer.Serialize(new{n,variables=5*n,rows=2*n+7,r.Status,r.Objective,r.PeakStates,r.Transitions,solveMs=solve,verifyMs=verify}));return;
        }
        if(args is not ["factory-audit",var output])throw new ArgumentException("factory command");
        int baseCases=0,dynamic=0,changed=0,mutations=0,infeasible=0,genericOptimal=0,genericGap=0,genericUnsupported=0,budgetRefusals=0;
        long referenceTotal=0,optimizedTotal=0;
        using var writer=new StreamWriter(new FileStream(output,FileMode.CreateNew));
        void Store(FactoryInput f,FactoryReceipt r)=>writer.WriteLine(JsonSerializer.Serialize(new{input=f,receipt=r},CertifiedQuotient.Json));
        void Reject(Action test){bool rejected=false;try{test();}catch(Exception e)when(e is ArgumentException or InvalidOperationException or NotSupportedException or FormatException){rejected=true;}if(!rejected)throw new Exception("factory tamper");mutations++;}
        for(int seed=1;seed<=24;seed++)
        {
            var f=Fixture(seed,3+seed%4);var m=FactoryModel.Compile(f);var r=FactoryProducer.Solve(f);FactoryVerifier.Replay(f,r);
            if(r.Status!="ProvenOptimal")throw new Exception("baseline infeasible");
            baseCases++;Store(f,r);long actual=long.Parse(r.Objective!);
            long baseline=f.Products.Sum(p=>(long)p.Demand1*p.OutsourceCost1+p.Demand2*p.OutsourceCost2);
            if(actual>baseline)throw new Exception("outsourcing baseline");referenceTotal+=baseline;optimizedTotal+=actual;
            if(seed<=8)
            {
                var g=new IndustrialUnified(treeEnabled:true,pivotEnabled:true).Decide(m);
                if(g.Status=="Unsupported")genericUnsupported++;
                else{IndustrialUnified.Replay(m,g);Q z=ExactToken.Parse(g.Objective!,true);if(z<actual||g.Bound is not null&&ExactToken.Parse(g.Bound,true)>actual)throw new Exception("generic contradiction");if(g.Status=="ProvenOptimal"){if(z!=actual)throw new Exception("generic optimum");genericOptimal++;}else genericGap++;}
            }
            for(int kind=0;kind<4;kind++)
            {
                var next=Revise(f,kind);var q=FactoryProducer.Solve(next);FactoryVerifier.Replay(next,q);dynamic++;Store(next,q);
                if(!r.X!.SequenceEqual(q.X??[]))changed++;
                Reject(()=>FactoryVerifier.Replay(next,r));
            }
            Reject(()=>FactoryVerifier.Replay(f,r with{Objective=(actual-1).ToString()}));
            Reject(()=>FactoryVerifier.Replay(f,r with{X=Enumerable.Repeat("0",r.X!.Length).ToArray()}));
            Reject(()=>FactoryVerifier.Replay(f,r with{Status="ProvenInfeasible",X=null,Objective=null}));
            var impossible=f with{Limits=default,Products=f.Products.Select(p=>p with{OutsourceCap1=0,OutsourceCap2=0}).ToArray()};
            var no=FactoryProducer.Solve(impossible);FactoryVerifier.Replay(impossible,no);if(no.Status!="ProvenInfeasible")throw new Exception("infeasible scenario");infeasible++;Store(impossible,no);
            try{_=FactoryProducer.Solve(f,1,1);throw new Exception("budget accepted");}catch(NotSupportedException){budgetRefusals++;}
        }
        Console.WriteLine(JsonSerializer.Serialize(new{baseCases,dynamic,changed,mutations,infeasible,genericOptimal,genericGap,genericUnsupported,budgetRefusals,referenceTotal,optimizedTotal,valid=true}));
    }
}
