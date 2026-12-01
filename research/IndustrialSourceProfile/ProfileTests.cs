using System.Text.Json;
using IndustrialGeneralMath;
using WowDi.Research.Sparse;
internal static class ProfileTests
{
    internal static void Run(string[] args)
    {
        if(args is ["profile-audit"])
        {
            const string h="NAME T\nROWS\n N O\n G R\nCOLUMNS\n M 'MARKER' 'INTORG'\n X O 2 R 1\n E 'MARKER' 'INTEND'\nRHS\n RHS R 1\nBOUNDS\n";
            int checks=0;void Need(bool b){if(!b)throw new Exception("profile test");checks++;}
            for(int i=0;i<200;i++)
            {
                var s=h+" UP B X "+i+"\nENDATA\n";
                var m=StrictMps.Parse(s,true);
                Need(m.Variables[0].Integer&&m.Variables[0].Lower==0&&m.Variables[0].Upper==i);
                Need(DomainAudit.Compare(s,m)==1);
                bool strict=false;try{_=StrictMps.Parse(s);}catch(NotSupportedException){strict=true;}Need(strict);
                var bad=m with{Variables=[m.Variables[0] with{Upper=i+1}]};
                bool refused=false;try{_=DomainAudit.Compare(s,bad);}catch(InvalidOperationException){refused=true;}Need(refused);
            }
            foreach(string bound in new[]{" UP B X -1"," LO B X 0"," LI B X 0"," PL B X"," MI B X","", " UP B X 1\n UP B X 2"})
            {
                bool refused=false;try{_=StrictMps.Parse(h+bound+"\nENDATA\n",true);}catch(Exception e)when(e is FormatException or NotSupportedException){refused=true;}Need(refused);
            }
            Console.WriteLine(JsonSerializer.Serialize(new{checks,valid=true}));return;
        }
        if(args is ["profile-public",var path,var proof])
        {
            var source=DomainAudit.Read(path,out var extended);
            DomainAudit.NativeCrossCheck(path,source.Model,source.SourceSha256);
            var result=new IndustrialUnified().Decide(source.Model);
            if(result.Status!="Unsupported")IndustrialUnified.Replay(source.Model,result);
            using var f=new FileStream(proof,FileMode.CreateNew);
            JsonSerializer.Serialize(f,new{profile="explicit-upper-v1",source=source.SourceSha256,semantic=source.SemanticSha256,receipt=result},CertifiedQuotient.Json);
            Console.WriteLine(JsonSerializer.Serialize(new{extended,source=source.SourceSha256,semantic=source.SemanticSha256,result.Status,result.Objective,result.Bound,sourceDomainAudit=true,nativeCrossCheck=true}));
            return;
        }
        if(args is ["profile-replay",var path2,var expected,var proof2])
        {
            var source=DomainAudit.Read(path2,out var extended);
            if(source.SourceSha256!=expected)throw new InvalidOperationException("trusted raw source");
            if(new FileInfo(proof2).Length>32*1024*1024)throw new NotSupportedException("proof size");
            using var doc=JsonDocument.Parse(File.ReadAllBytes(proof2));var e=doc.RootElement;
            var keys=e.EnumerateObject().Select(p=>p.Name).Order(StringComparer.Ordinal).ToArray();if(!keys.SequenceEqual(new[]{"profile","receipt","semantic","source"}))throw new FormatException("proof envelope");
            if(e.GetProperty("source").GetString()!=expected||e.GetProperty("semantic").GetString()!=source.SemanticSha256||e.GetProperty("profile").GetString()!="explicit-upper-v1")throw new InvalidOperationException("source proof binding");
            var result=e.GetProperty("receipt").Deserialize<ConvergenceReceipt>(CertifiedQuotient.Json)!;
            IndustrialUnified.Replay(source.Model,result);
            Console.WriteLine(JsonSerializer.Serialize(new{result.Status,result.Objective,result.Bound,extended,replay=true,searchInvoked=false}));return;
        }
        throw new ArgumentException("profile command");
    }
}
