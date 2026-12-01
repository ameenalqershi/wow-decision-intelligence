using System.Text.Json;
using IndustrialGeneralMath;
using WowDi.Research.Sparse;
internal static class TreeDirected
{
    internal static void Run()
    {
        int valid=0,refused=0,infeasible=0,budget=0;
        void Reject(Action action)
        {
            bool failed=false;
            try{action();}catch(Exception ex)when(ex is ArgumentException or InvalidOperationException or NotSupportedException or FormatException){failed=true;}
            if(!failed)throw new Exception("expected rejection");refused++;
        }
        for(int seed=1;seed<=48;seed++)
        {
            bool max=seed%2==0;Q sign=max?-1:1;
            int shift=seed%5-2;
            Q d=Q.Of(seed%7+1,10),cap=d/2;
            var m=new LinearModel(max,Q.Of(seed%3,7),
                [new("i",shift,shift+2,true,sign*Q.Of(seed%11+1,3)),new("y",0,cap,false,sign*10)],
                [new("demand",shift+d,null,[(0,1),(1,1)])]);
            Q[] incumbent=[shift+1,0];
            var t=BranchProducer.Produce(m,incumbent);
            var z=BranchVerifier.Check(m,incumbent,t);
            // Independent oracle: i=shift is impossible; i=shift+1 is feasible at y=0 and strictly cheaper than shift+2.
            if(z!=m.Offset+m.Variables[0].Cost*(shift+1)||!t.Nodes.Any(x=>x.Kind=="infeasible"))throw new Exception("signed branch");
            valid++;infeasible+=t.Nodes.Count(x=>x.Kind=="infeasible");
            Reject(()=>BranchProducer.Produce(m,incumbent,1));budget++;
            Reject(()=>BranchVerifier.Check(m,[shift,0],t));
            Reject(()=>BranchVerifier.Check(m,incumbent,new BranchProof([new("bound",X:["0","0"],Y:["0"])])));
            var bad=t.Nodes.ToArray();int k=Array.FindIndex(bad,x=>x.Kind=="infeasible");bad[k]=bad[k] with{Y=["0"]};
            Reject(()=>BranchVerifier.Check(m,incumbent,new(bad)));
        }
        Console.WriteLine(JsonSerializer.Serialize(new{valid,infeasible,budget,refused,passed=true}));
    }
}
