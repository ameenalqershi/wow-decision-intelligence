using System.IO.Compression;
using System.Text.Json;
internal static class GapMpsControl
{
    internal static void Run(string dir,string output){
        Directory.CreateDirectory(output);
        foreach(string file in Directory.GetFiles(dir,"*.mps.gz").Order()){
            var input=WeightedMps.Read(file);var m=MatrixAdmission.From(input);MatrixAdmission.Check(m);
            if(m.N!=20||m.Rows.Length!=12)throw new Exception("P01 shape");
            var native=MatrixReference.Highs(m);if(native.Status!="Optimal"||native.Flow==null)throw new Exception("native");
            long nativeValue=MatrixAdmission.Value(m,native.Flow),exact=m.Sense=="max"?long.MinValue:long.MaxValue;long examined=0;var x=new long[20];
            void Visit(int j){if(j<10){for(int i=-1;i<2;i++){if(i>=0)x[i*10+j]=1;Visit(j+1);if(i>=0)x[i*10+j]=0;}return;}examined++;if(!GapDpQualification.TryWitness(m,x,out long v))return;exact=m.Sense=="max"?Math.Max(exact,v):Math.Min(exact,v);}
            Visit(0);
            var estimate=GapCapacityDp.Estimate(m,2,10);GapDpProof? proof=null;
            if(m.Sense=="max"){proof=GapCapacityDp.Solve(m,2,10)??throw new Exception("max route");if(!GapCapacityDp.Verify(m,proof)||proof.Value!=333||exact!=333)throw new Exception("max");}
            else if(estimate!=null||exact!=0)throw new Exception("min");
            if(nativeValue!=exact)throw new Exception("reference");
            Console.WriteLine(JsonSerializer.Serialize(new{file=Path.GetFileName(file),m.Sense,exact,nativeValue,examined,estimate,proof,source=m},CertifiedQuotient.Json));
            if(m.Sense=="max"){
                var b=GapBound.Produce(m,2,10);var w=GapPrimal.Construct(m,2,10,b,true);var old=GapCertifiedTree.Solve(m,GapCombined.Produce(m,GapCapacityBound.Produce(m,b),w),8192);GapCertifiedTree.Verify(m,old);
                var h=new DpHistory(100,"P01-public-benchmark","external",2,10,m,old,[m,m,m,m]);
                File.WriteAllBytes(Path.Combine(output,"100.json"),JsonSerializer.SerializeToUtf8Bytes(h,CertifiedQuotient.Json));
            }
        }
    }
}
