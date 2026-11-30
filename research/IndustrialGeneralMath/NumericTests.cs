using System.IO.Compression;
namespace IndustrialGeneralMath;
internal static class NumericTests
{
    internal static void Run()
    {
        int count=0;
        foreach(string token in new[]{".-1","1e","1.2.3","1e+-2","--2","1/2/3","1/-2","NaN","Infinity","1 2","1e2147483648","1e-2147483648","1/0","١٢"})
        {
            bool rejected=false;try{_=ExactToken.Parse(token,true);}catch(Exception e) when(e is FormatException or OverflowException or DivideByZeroException){rejected=true;}
            if(!rejected)throw new Exception("accepted "+token);count++;
        }
        foreach(string token in new[]{".5","5.","-0.25","1e-3","+2E+3","1/3","-9223372036854775808"})
        { _=ExactToken.Parse(token,true);count++;}
        var p=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".mps.gz");
        try
        {
            using(var f=File.Create(p))using(var z=new GZipStream(f,CompressionLevel.Optimal))using(var w=new StreamWriter(z))w.Write("NAME T\nROWS\n N O\nCOLUMNS\n X O 1\nENDATA\n");
            var bytes=File.ReadAllBytes(p);_=StrictMps.Read(p);count++;
            foreach(var bad in new[]{bytes[..^4],bytes[..^8],bytes.Select((v,i)=>i==bytes.Length-8?(byte)(v^1):v).ToArray()})
            {
                File.WriteAllBytes(p,bad);bool rejected=false;
                try{_=StrictMps.Read(p);}catch(Exception e) when(e is InvalidDataException or FormatException){rejected=true;}
                if(!rejected)throw new Exception("damaged gzip accepted");count++;
            }
        }
        finally{File.Delete(p);}
        Console.WriteLine($"strict_number_and_gzip_checks={count}; PASS");
    }
}
