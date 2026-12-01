using System.Text.Json;
internal static class GapDpBranchAudit
{
    internal static void Run(){
        int cases=0,closed=0,terminals=0,rejected=0;long masks=0;
        for(int h=0;h<128;h++){
            var m=GapCertifiedTree.Model(4650101+h,3,4);var b=GapBound.Produce(m,3,4);var x=GapPrimal.Construct(m,3,4,b,true);var f=GapCombined.Produce(m,GapCapacityBound.Produce(m,b),x);
            var p=GapDpTree.Solve(m,f,128);GapDpTree.Verify(m,p);
            long exact=0;for(int mask=0;mask<1<<m.N;mask++){masks++;var z=Enumerable.Range(0,m.N).Select(k=>(long)((mask>>k)&1)).ToArray();if(m.Rows.Any(row=>row.Index.Select((k,j)=>row.Coeff[j]*z[k]).Sum()>row.U))continue;exact=Math.Max(exact,MatrixAdmission.Value(m,z));}
            if(p.Tree.Lower>exact||p.Tree.Upper<exact||p.Tree.Lower!=p.Tree.Upper)throw new Exception("oracle");
            if(p.Tree.Lower==p.Tree.Upper)closed++;terminals+=p.Closures;
            bool bad=false;try{GapDpTree.Verify(m,p with{Closures=p.Closures+1});}catch{bad=true;}if(!bad)throw new Exception("tamper");rejected++;
            cases++;Console.WriteLine(JsonSerializer.Serialize(new{kind="case",h,m,p,exact},CertifiedQuotient.Json));
        }
        Console.WriteLine(JsonSerializer.Serialize(new{kind="summary",cases,closed,terminals,masks,rejected,valid=true}));
    }
}
