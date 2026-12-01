using System.Text.Json;
internal static class GapDpAudit
{
    internal static void Regression(string file){
        var rows=File.ReadLines(file).Select(l=>JsonDocument.Parse(l).RootElement.Clone()).GroupBy(e=>(e.GetProperty("h").GetInt32(),e.GetProperty("mode").GetInt32()));
        int count=0,closed=0,open=0,already=0,improve=0,agreement=0;long min=long.MaxValue,max=0;var gaps=new List<long>();
        foreach(var g in rows){
            var a=g.Single(e=>e.GetProperty("arm").GetString()=="fresh128");var b=g.Single(e=>e.GetProperty("arm").GetString()=="transport");
            var m=a.GetProperty("m").Deserialize<IntegralMatrix>(CertifiedQuotient.Json)!;var other=b.GetProperty("m").Deserialize<IntegralMatrix>(CertifiedQuotient.Json)!;
            if(MatrixAdmission.Digest(m)!=MatrixAdmission.Digest(other))throw new Exception("source");
            var tree=a.GetProperty("proof").Deserialize<GapTreeProof>(CertifiedQuotient.Json)!;var tr=b.GetProperty("proof").Deserialize<GapRevisionProof>(CertifiedQuotient.Json)!;
            GapCertifiedTree.Verify(m,tree);GapRevisionTransport.Verify(m,tr);
            int t=a.GetProperty("t").GetInt32();var p=GapCapacityDp.Solve(m,3,t)??throw new Exception("regression gate");
            if(!GapCapacityDp.Verify(m,p))throw new Exception("oracle");
            var native=MatrixReference.Highs(m);if(native.Status!="Optimal"||native.Value!= -p.Value)throw new Exception("HiGHS mismatch");agreement++;
            bool prior=tree.Lower==tree.Upper||tr.Lower==tr.Upper;long gap=p.Value-Math.Max(tree.Lower,tr.Lower);
            if(p.Value>Math.Min(tree.Upper,tr.Upper)||gap<0||prior&&gap!=0)throw new Exception("archive mismatch");
            if(prior)closed++;else{open++;if(t!=20)throw new Exception("open dimension");if(gap==0)already++;else{improve++;min=Math.Min(min,gap);max=Math.Max(max,gap);gaps.Add(gap);}}
            count++;Console.WriteLine(JsonSerializer.Serialize(new{kind="case",h=g.Key.Item1,mode=g.Key.Item2,t,prior,gap,p,estimate=GapCapacityDp.Estimate(m,3,t),native=native.Status},CertifiedQuotient.Json));
        }
        Console.WriteLine(JsonSerializer.Serialize(new{kind="summary",count,closed,open,already,improve,min,max,agreement,gaps}));
    }
    internal static void Audit(){
        int cases=0,rejected=0;long masks=0;
        for(int h=0;h<256;h++){
            var m=GapCertifiedTree.Model(4620101+h,3,4);
            if(h%4==0)m.Rows[0]=m.Rows[0] with{U=0};
            if(h%4==1){m.Rows[0]=new([],[],0,0);}
            if(h%4==2)Array.Fill(m.Cost,1);
            var p=GapCapacityDp.Solve(m,3,4)??throw new Exception("audit gate");if(!GapCapacityDp.Verify(m,p))throw new Exception("verify");
            long exact=0;for(int mask=0;mask<1<<m.N;mask++){masks++;var x=Enumerable.Range(0,m.N).Select(k=>(long)((mask>>k)&1)).ToArray();if(m.Rows.Any(row=>row.Index.Select((k,j)=>row.Coeff[j]*x[k]).Sum()>row.U))continue;exact=Math.Max(exact,MatrixAdmission.Value(m,x));}
            if(p.Value!=exact)throw new Exception("oracle");
            void Reject(GapDpProof q){bool ok=false;try{GapCapacityDp.Verify(m,q);}catch{ok=true;}if(!ok)throw new Exception("mutation");rejected++;}
            Reject(p with{Digest="wrong"});Reject(p with{Value=p.Value+1});var bad=p.Witness.ToArray();bad[0]=2;Reject(p with{Witness=bad});
            var side=m with{Rows=m.Rows.Append(new WeightedRow([0],[1],0,0)).ToArray()};
            if(GapCapacityDp.Solve(side,3,4)!=null||GapCapacityDp.Solve(m,3,4,()=>true)!=null||GapCapacityDp.Solve(m,3,4,work:1)!=null)throw new Exception("abstention");
            cases++;Console.WriteLine(JsonSerializer.Serialize(new{kind="case",h,m,p,exact},CertifiedQuotient.Json));
        }
        Console.WriteLine(JsonSerializer.Serialize(new{kind="summary",cases,masks,rejected,sideAbstentions=cases,stopAbstentions=cases,workAbstentions=cases,valid=true}));
    }
}
