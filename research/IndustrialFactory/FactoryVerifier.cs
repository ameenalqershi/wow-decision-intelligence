using IndustrialGeneralMath;
using WowDi.Research.Sparse;
internal static class FactoryVerifier
{
    // Independent backward memoization, enumerating all integer inventories instead of producer endpoint formula.
    // The continuous inventory interval has integer endpoints; linear objective reaches its minimum at an endpoint.
    private sealed record Option(int[] Use,long Value);
    internal static long? Optimum(FactoryInput f)
    {
        FactoryModel.Admit(f);
        var choices=new List<Option>[f.Products.Length];
        for(int i=0;i<f.Products.Length;i++)
        {
            var p=f.Products[i];choices[i]=[];
            for(int mask=0;mask<4;mask++)
            {
                int b1=mask&1,b2=mask>>1;long? best=null;
                for(int inventory=0;inventory<=p.Storage;inventory++)
                {
                    int buy1=p.Demand1+inventory-2*b1,buy2=p.Demand2-inventory-2*b2;
                    if(buy1<0||buy1>p.OutsourceCap1||buy2<0||buy2>p.OutsourceCap2)continue;
                    long value=checked((long)b1*p.BatchCost1+b2*p.BatchCost2+buy1*p.OutsourceCost1+buy2*p.OutsourceCost2+inventory*p.Holding);
                    if(best is null||value<best)best=value;
                }
                if(best is {} z)choices[i].Add(new([b1*p.Labor1,b1*p.Energy1,b1*p.Material1,b2*p.Labor2,b2*p.Energy2,b2*p.Material2,b1*p.BatchCost1+b2*p.BatchCost2],z));
            }
        }
        // Compute suffix maxima independently from the verifier's own enumerated choices.
        var maxRemaining=new int[choices.Length+1,7];
        for(int i=choices.Length-1;i>=0;i--)
        {
            if(choices[i].Count==0)return null;
            for(int j=0;j<7;j++)maxRemaining[i,j]=checked(maxRemaining[i+1,j]+choices[i].Max(o=>o.Use[j]));
        }
        var memo=new Dictionary<(int,FactoryResources),long?>();long calls=0;var watch=System.Diagnostics.Stopwatch.StartNew();
        long? Visit(int i,FactoryResources remaining)
        {
            if(++calls>2000000||watch.Elapsed.TotalSeconds>10)throw new NotSupportedException("verification budget");
            if(i==choices.Length)return 0;
            int R(int j)=>Math.Min(remaining.At(j),maxRemaining[i,j]);
            remaining=new(R(0),R(1),R(2),R(3),R(4),R(5),R(6));
            if(memo.TryGetValue((i,remaining),out var old))return old;
            if(memo.Count>=500000)throw new NotSupportedException("verification states");
            long? min=null;
            foreach(var o in choices[i])
            {
                int[] r=Enumerable.Range(0,7).Select(k=>remaining.At(k)-o.Use[k]).ToArray();
                if(r.Any(v=>v<0))continue;
                var suffix=Visit(i+1,new(r[0],r[1],r[2],r[3],r[4],r[5],r[6]));
                if(suffix is {} s){long value=checked(o.Value+s);if(min is null||value<min)min=value;}
            }
            memo.Add((i,remaining),min);return min;
        }
        return Visit(0,f.Limits);
    }
    internal static void Replay(FactoryInput f,FactoryReceipt r)
    {
        var m=FactoryModel.Compile(f);
        if(r.Digest!=StrictMps.SemanticHash(m))throw new InvalidOperationException("factory source identity");
        // Independently check original typed data as well as the generic compiled model.
        long? optimum=Optimum(f);
        if(optimum is null)
        {
            if(r.Status!="ProvenInfeasible"||r.Objective is not null||r.X is not null)throw new InvalidOperationException("infeasible factory claim");
            return;
        }
        if(r.Status!="ProvenOptimal"||r.X is null||r.Objective is null||r.X.Length!=5*f.Products.Length)throw new InvalidOperationException("factory receipt");
        var x=r.X.Select(t=>ExactToken.Parse(t,true)).ToArray();
        var proof=ExactLinear.Check(m,x,null);
        if(proof.Status!=Verdict.VerifiedFeasible||proof.Objective!=Q.Of(optimum.Value)||ExactToken.Parse(r.Objective,true)!=proof.Objective)throw new InvalidOperationException("factory exact objective");
        var use=new Q[7];Q cost=0;
        for(int i=0;i<f.Products.Length;i++)
        {
            var p=f.Products[i];Q b1=x[5*i],b2=x[5*i+1],q1=x[5*i+2],q2=x[5*i+3],s=x[5*i+4];
            if(b1!=0&&b1!=1||b2!=0&&b2!=1||q1<0||q1>p.OutsourceCap1||q2<0||q2>p.OutsourceCap2||s<0||s>p.Storage||2*b1+q1-s!=p.Demand1||2*b2+q2+s!=p.Demand2)throw new InvalidOperationException("typed feasibility");
            use[0]+=b1*p.Labor1;use[1]+=b1*p.Energy1;use[2]+=b1*p.Material1;use[3]+=b2*p.Labor2;use[4]+=b2*p.Energy2;use[5]+=b2*p.Material2;use[6]+=b1*p.BatchCost1+b2*p.BatchCost2;
            cost+=b1*p.BatchCost1+b2*p.BatchCost2+q1*p.OutsourceCost1+q2*p.OutsourceCost2+s*p.Holding;
        }
        if(Enumerable.Range(0,7).Any(i=>use[i]>f.Limits.At(i))||cost!=Q.Of(optimum.Value))throw new InvalidOperationException("typed resource/cost");
    }
}
