using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
internal static class GapEarlyIndustrial
{
    internal static void Run(string dir){
        foreach(string path in Directory.GetFiles(dir,"*.mps.gz").Order()){
            string sha=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
            IntegralMatrix? m=null;string? reason=null;var watch=Stopwatch.StartNew();
            try{m=MatrixAdmission.From(WeightedMps.Read(path));MatrixAdmission.Check(m);}
            catch(Exception ex)when(ex is ArgumentException or NotSupportedException or OverflowException or System.IO.InvalidDataException){reason=ex.Message;m=null;}
            var eligible=new List<object>();
            if(m!=null)for(int r=1;r<=8;r++){
                if(m.N%r!=0)continue;int t=m.N/r;
                if(GapCapacityDp.Estimate(m,r,t) is {} estimate)eligible.Add(new{r,t,estimate});
            }
            Console.WriteLine(JsonSerializer.Serialize(new{name=Path.GetFileName(path),sha,parsed=m!=null,n=m?.N,rows=m?.Rows.Length,sense=m?.Sense,reason=reason??(eligible.Count==0?"strict optional max-GAP/size admission":"eligible"),baselineEligible=eligible.Count>0,challengerEligible=eligible.Count>0,eligible,admissionMs=watch.Elapsed.TotalMilliseconds}));
        }
    }
}
