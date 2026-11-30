using System.Text.Json;
using IndustrialGeneralMath;
using WowDi.Research.Sparse;
internal static class InfeasibleLeafTests
{
    private static LinearModel Model(int seed)
    {
        bool max=seed%2==0;
        Q rhs=Q.Of(seed%7+1,10),upper=rhs/2,c=Q.Of(seed%11+1,3);
        return new(max,Q.Of(seed%5,7),[new("x",0,2,true,max?-c:c),new("y",0,upper,false,max?-10*c:10*c)],
            [new("demand",rhs,null,[(0,1),(1,1)])]);
    }
    internal static void Run(string[] args)
    {
        if(args is ["leaf-replay",var path])
        {
            int n=0;foreach(var line in File.ReadLines(path)){using var doc=JsonDocument.Parse(line);var e=doc.RootElement;IndustrialUnified.Replay(Model(e.GetProperty("seed").GetInt32()),e.GetProperty("receipt").Deserialize<ConvergenceReceipt>(CertifiedQuotient.Json)!);n++;}
            Console.WriteLine($"replayed={n}; PASS");return;
        }
        if(args is not ["leaf-audit",var dest])throw new ArgumentException("leaf audit");
        using var f=new StreamWriter(new FileStream(dest,FileMode.CreateNew));
        int proven=0,rejected=0,withoutExtension=0;
        for(int seed=1;seed<=50;seed++)
        {
            var m=Model(seed);
            bool baselineRefused=false;try{_=FiniteMipProof.Produce(m,false);}catch(Exception ex)when(ex is ArgumentException or OverflowException or InvalidOperationException or NotSupportedException){baselineRefused=true;}
            if(!baselineRefused)throw new Exception("baseline ablation");withoutExtension++;
            var r=new IndustrialUnified().Decide(m);
            Q oracle=m.Offset+m.Variables[0].Cost;
            if(r.Status!="ProvenOptimal"||Q.Parse(r.Objective!)!=oracle)throw new Exception("leaf optimum");
            var c=r.Components.Single();var proof=c.Finite??throw new Exception("finite proof missing");
            if(proof.Leaves.Length!=3||!proof.Leaves[0].Infeasible||proof.Leaves[1].Infeasible||proof.Leaves[2].Infeasible)throw new Exception("leaf coverage");
            IndustrialUnified.Replay(m,r);proven++;
            void Reject(FixedLeaf bad)
            {
                var leaves=proof.Leaves.ToArray();leaves[0]=bad;
                bool fail=false;try{IndustrialUnified.Replay(m,r with{Components=[c with{Finite=new(leaves)}]});}catch(InvalidOperationException){fail=true;}
                if(!fail)throw new Exception("bad leaf accepted");rejected++;
            }
            Reject(proof.Leaves[0] with{Y=["0"]});
            Reject(proof.Leaves[0] with{X=["0","0"]});
            Reject(proof.Leaves[0] with{Infeasible=false});
            f.WriteLine(JsonSerializer.Serialize(new{seed,receipt=r},CertifiedQuotient.Json));
        }
        Console.WriteLine(JsonSerializer.Serialize(new{proven,infeasibleLeaves=proven,rejected,withoutExtension,valid=true}));
    }
}
