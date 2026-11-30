using System.Text.Json;
using WowDi.Research.Sparse;
namespace IndustrialGeneralMath;
internal static class CertificateTests
{
    internal static void Run()
    {
        int tests=0;void Need(bool ok,string label){if(!ok)throw new Exception(label);tests++;}
        string folder=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
        try
        {
            string text="NAME L\nROWS\n N O\n G D\nCOLUMNS\n X O 2 D 1\n Y O 3 D 1\nRHS\n RHS D 2.5\nENDATA\n";
            string path=Path.Combine(folder,"model.mps");File.WriteAllText(path,text);
            var source=StrictMps.Read(path);
            string proof=JsonSerializer.Serialize(new{source=source.SourceSha256,semantic=source.SemanticSha256,kind="optimality",primal=new{X="5/2",Y="0"},dual=new{D="2"}});
            Receipt Check(string p)=>SourceCertificate.Check(path,source.SourceSha256,source.SemanticSha256,p);
            Need(Check(proof).Status==Verdict.ProvenOptimal,"valid source-bound proof");
            foreach(var invalid in new[]{
                proof.Replace("\"X\":\"5/2\"","\"Z\":\"5/2\""),
                proof.Replace("\"X\":\"5/2\"","\"X\":\"5/2\",\"X\":\"5/2\""),
                proof.Replace("\"X\":\"5/2\"","\"X\":2.5"),
                proof.Replace("\"X\":\"5/2\"","\"X\":\"2.5\""),
                proof.Replace("\"X\":\"5/2\"","\"X\":\"1/0\""),
                proof.Replace("\"X\":\"5/2\"","\"X\":\"2\""),
                proof.Replace("\"Y\":\"0\"","\"Y\":\"0\",\"Z\":\"0\""),
                proof.Replace("\"D\":\"2\"","\"F\":\"2\""),
                proof.Replace(source.SourceSha256,new string('0',64)),
                proof.Replace(source.SemanticSha256,new string('0',64)),
                proof[..^1],proof+",",proof.Replace("\"kind\":","\"extra\":0,\"kind\":"),
                proof.Replace("\"kind\":","\"kind\":\"optimality\",\"kind\":")
            })Need(Check(invalid).Status==Verdict.Rejected,"tampered proof accepted");
            Need(Check(proof.Replace("\"D\":\"2\"","\"D\":\"1\"")).Status==Verdict.CertifiedGap,"downgrade weak dual");
            Need(Check(proof.Replace("\"D\":\"2\"","\"D\":\"-2\"")).Status==Verdict.VerifiedFeasible,"downgrade invalid dual");
            File.WriteAllText(path,text.Replace("2.5","2.6"));
            Need(Check(proof).Status==Verdict.Rejected,"changed RHS");
            File.WriteAllText(path,text.Replace("2.5","25e-1"));
            Need(Check(proof).Status==Verdict.Rejected,"byte identity changed despite equal semantics");
        }
        finally{Directory.Delete(folder,true);}
        Console.WriteLine($"source_certificate_checks={tests}; PASS");
    }
}
