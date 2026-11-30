using AdvancedResearch.Blocks;
using AdvancedResearch.Search;
using AdvancedResearch.Dominance;
using System.Text.Json;
try
{
    if(args.Length!=3)throw new ArgumentException("model proof trusted-sha256");
    using var budget=new CancellationTokenSource(TimeSpan.FromSeconds(15));
    var bytes=ProofWire.Read(args[0]);var hash=ProofWire.Hash(bytes);
    if(hash!=args[2])throw new FormatException("identity");
    var m=BlockWireModel.Read(ProofWire.Decode<WireModel>(bytes),budget.Token);
    var cert=ProofWire.Decode<SearchWire>(ProofWire.Read(args[1]));
    if(cert.Schema!="aai-search/1"||cert.ModelSha256!=hash||cert.Multipliers.Length!=m.Rows.Length||
        cert.Point is {} x&&x.Length!=m.Variables.Length)throw new FormatException("certificate admission");
    var c=new SearchCertificate(cert.Plan,cert.Multipliers.Select(BlockWireModel.Number).ToArray(),cert.Point?.Select(BlockWireModel.Number).ToArray());
    var result=SearchProof.Verify(m,c,budget.Token)??throw new FormatException("invalid certificate");
    Console.WriteLine(JsonSerializer.Serialize(new{status=result.Status,modelSha256=hash,bound=result.Bound?.ToString(),objective=result.Objective?.ToString(),producerInvoked=false}));return 0;
}
catch(Exception e) when(e is ArgumentException or FormatException or IOException or JsonException or OverflowException or DivideByZeroException or NullReferenceException or OperationCanceledException)
{
    Console.WriteLine(JsonSerializer.Serialize(new{status="Rejected",reason=e.GetType().Name}));return 1;
}
