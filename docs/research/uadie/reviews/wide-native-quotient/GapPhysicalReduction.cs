using System.Diagnostics;
using System.Text.Json;
internal record GapProjection(string Digest,string Mode,int[] Keep,IntegralMatrix? Reduced,GapCombinedProof? Combined);
internal static class GapPhysicalReduction
{
    internal static GapProjection Produce(IntegralMatrix m,int r,int t,GapCombinedProof? f){
        GapUpperVerifier.Admit(m,r,t);if(f!=null)GapCombined.Verify(m,f);
        if(f!=null&&(f.Bound.Resources!=r||f.Bound.Tasks!=t))throw new Exception("dimensions");
        var drop=new bool[m.N];for(int i=0;i<r;i++){var row=m.Rows[i];for(int k=0;k<row.Index.Length;k++)if(row.Coeff[k]>row.U)drop[row.Index[k]]=true;}
        if(f!=null)foreach(int k in f.Excluded)drop[k]=true;
        int[] keep=Enumerable.Range(0,m.N).Where(k=>!drop[k]).ToArray();
        var map=Enumerable.Repeat(-1,m.N).ToArray();for(int j=0;j<keep.Length;j++)map[keep[j]]=j;
        IntegralMatrix? reduced=null;
        if(keep.Length>0){
            var rows=m.Rows.Select(row=>{var pairs=row.Index.Select((k,j)=>(k,a:row.Coeff[j])).Where(x=>map[x.k]>=0).ToArray();return new WeightedRow(pairs.Select(x=>map[x.k]).ToArray(),pairs.Select(x=>x.a).ToArray(),row.L,row.U);}).ToArray();
            reduced=new(keep.Length,new long[keep.Length],Enumerable.Repeat(1L,keep.Length).ToArray(),keep.Select(k=>m.Cost[k]).ToArray(),0,"max",rows);
        }
        return new(MatrixAdmission.Digest(m),f==null?"feasible":"optimal",keep,reduced,f);
    }
    internal static void Verify(IntegralMatrix m,int r,int t,GapProjection p){
        GapUpperVerifier.Admit(m,r,t);if(p.Digest!=MatrixAdmission.Digest(m)||p.Mode!=(p.Combined==null?"feasible":"optimal"))throw new Exception("binding");
        if(p.Combined!=null){GapCombined.Verify(m,p.Combined);if(p.Combined.Bound.Resources!=r||p.Combined.Bound.Tasks!=t)throw new Exception("dimensions");}
        var forbidden=p.Combined?.Excluded.ToHashSet()??new HashSet<int>();
        var loads=m.Rows.Take(r).Select(row=>row.Index.Select((k,j)=>(k,a:row.Coeff[j])).ToDictionary(x=>x.k,x=>x.a)).ToArray();
        var expected=Enumerable.Range(0,m.N).Where(k=>loads[k/t].GetValueOrDefault(k)<=m.Rows[k/t].U&&!forbidden.Contains(k)).ToArray();
        if(!expected.SequenceEqual(p.Keep))throw new Exception("column map");
        if(expected.Length==0){if(p.Reduced!=null)throw new Exception("zero column");return;}
        var q=p.Reduced??throw new Exception("missing matrix");MatrixAdmission.Check(q);
        if(q.N!=expected.Length||q.Sense!=m.Sense||q.Offset!=m.Offset||q.Rows.Length!=m.Rows.Length||q.Lower.Any(v=>v!=0)||q.Upper.Any(v=>v!=1)||!q.Cost.SequenceEqual(expected.Select(k=>m.Cost[k])))throw new Exception("objective/domain");
        var retained=expected.ToHashSet();
        for(int i=0;i<m.Rows.Length;i++){
            var a=m.Rows[i];var b=q.Rows[i];
            if(a.L!=b.L||a.U!=b.U)throw new Exception("row bounds");
            var original=a.Index.Select((k,j)=>(k,v:a.Coeff[j])).Where(x=>retained.Contains(x.k)).OrderBy(x=>x.k);
            var rebuilt=b.Index.Select((k,j)=>(k:expected[k],v:b.Coeff[j])).OrderBy(x=>x.k);
            if(!original.SequenceEqual(rebuilt))throw new Exception("projection row");
        }
    }
    internal static long[] Lift(IntegralMatrix m,GapProjection p,long[] x){
        if(x.Length!=p.Keep.Length)throw new Exception("dimension");var y=new long[m.N];for(int k=0;k<x.Length;k++)y[p.Keep[k]]=x[k];
        long value=MatrixAdmission.Value(m,y);if(p.Reduced!=null&&value!=MatrixAdmission.Value(p.Reduced,x))throw new Exception("objective");return y;
    }
    internal static void Audit(){
        int cases=0,zero=0,rejected=0;long masks=0,feasible=0,optima=0,capacityRemoved=0,combinedRemoved=0;
        for(int h=0;h<96;h++){
            var m=GapCertifiedTree.Model(3780101+h,3,4);
            if(h==0){for(int i=0;i<3;i++)m.Rows[i]=new(Enumerable.Range(i*4,4).ToArray(),[1,1,1,1],0,0);}
            var b=GapBound.Produce(m,3,4);var x=GapPrimal.Construct(m,3,4,b,true);var f=GapCombined.Produce(m,GapCapacityBound.Produce(m,b),x);
            var a=Produce(m,3,4,null);var c=Produce(m,3,4,f);Verify(m,3,4,a);Verify(m,3,4,c);
            long best=-1;var opts=new List<long[]>();
            for(int mask=0;mask<1<<m.N;mask++){
                masks++;var y=Enumerable.Range(0,m.N).Select(k=>(long)((mask>>k)&1)).ToArray();
                if(m.Rows.Any(row=>row.Index.Select((k,j)=>row.Coeff[j]*y[k]).Sum()>row.U))continue;
                feasible++;var lift=Lift(m,a,a.Keep.Select(k=>y[k]).ToArray());if(!lift.SequenceEqual(y))throw new Exception("feasible preservation");
                long v=MatrixAdmission.Value(m,y);if(v>best){opts.Clear();best=v;}if(v==best)opts.Add(y);
            }
            foreach(var y in opts){var lift=Lift(m,c,c.Keep.Select(k=>y[k]).ToArray());if(!lift.SequenceEqual(y))throw new Exception("optimal preservation");optima++;}
            if(a.Keep.Length==0)zero++;capacityRemoved+=m.N-a.Keep.Length;combinedRemoved+=m.N-c.Keep.Length;
            void Reject(GapProjection bad){bool ok=false;try{Verify(m,3,4,bad);}catch{ok=true;}if(!ok)throw new Exception("tamper");rejected++;}
            Reject(a with{Digest="wrong"});Reject(c with{Mode="feasible"});Reject(a with{Keep=a.Keep.Append(m.N).ToArray()});
            if(a.Reduced!=null){var q=MatrixAdmission.Snapshot(a.Reduced);q.Cost[0]++;Reject(a with{Reduced=q});}
            cases++;Console.WriteLine(JsonSerializer.Serialize(new{kind="case",h,m,a,c,best,optima=opts.Count},CertifiedQuotient.Json));
        }
        Console.WriteLine(JsonSerializer.Serialize(new{kind="summary",cases,masks,feasible,optima,zero,capacityRemoved,combinedRemoved,rejected,valid=true}));
    }
    internal static void Study(){
        for(int h=0;h<18;h++){
            int r=h<9?10:30,t=100;var m=GapCertifiedTree.Model(3810101+h,r,t);
            // Tight capacity family: many individual arcs exceed capacity.
            for(int i=0;i<r;i++)m.Rows[i]=m.Rows[i] with{U=2+h%5};
            for(int j=0;j<3;j++){
                int arm=(h+j)%3;long start=Stopwatch.GetTimestamp();GapProjection? projection=null;IntegralMatrix? q=m;
                MatrixAdmission.Check(m);
                if(arm!=0){
                    GapCombinedProof? f=null;if(arm==2){var b=GapBound.Produce(m,r,t);var x=GapPrimal.Construct(m,r,t,b,true);f=GapCombined.Produce(m,GapCapacityBound.Produce(m,b),x);}
                    projection=Produce(m,r,t,f);Verify(m,r,t,projection);q=projection.Reduced;
                }
                var native=q==null?new NetworkDecision("Optimal",0,[],null,null):MatrixReference.Highs(q);
                long[]? witness=native.Flow==null?null:projection==null?native.Flow:Lift(m,projection,native.Flow);
                long? value=witness==null?null:MatrixAdmission.Value(m,witness);
                var evidence=new{m,projection,witness,value,status=native.Status};int bytes=JsonSerializer.SerializeToUtf8Bytes(evidence,CertifiedQuotient.Json).Length;
                double ms=(Stopwatch.GetTimestamp()-start)*1000d/Stopwatch.Frequency;
                Console.WriteLine(JsonSerializer.Serialize(new{h,arm=new[]{"original","capacity","combined"}[arm],variables=m.N,columns=q?.N??0,nnz=q?.Rows.Sum(row=>row.Index.Length)??0,status=native.Status,value,ms,bytes,evidence},CertifiedQuotient.Json));
            }
        }
    }
}
