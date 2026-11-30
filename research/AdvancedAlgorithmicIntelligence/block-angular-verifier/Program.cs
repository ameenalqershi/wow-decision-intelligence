using AdvancedResearch.Blocks;
using AdvancedResearch.Dominance;
using WowDi.Research.Sparse;
using System.Text.Json;
try
{
    if(args.Length!=3)throw new ArgumentException("model proof trusted-sha256");
    using var ct=new CancellationTokenSource(TimeSpan.FromSeconds(15));
    var bytes=ProofWire.Read(args[0]);var hash=ProofWire.Hash(bytes);
    if(hash!=args[2])throw new FormatException("identity");
    var m=BlockWireModel.Read(ProofWire.Decode<WireModel>(bytes),ct.Token);
    var cert=ProofWire.Decode<BlockWire>(ProofWire.Read(args[1]));
    if(cert.Schema!="aai-block/1"||cert.ModelSha256!=hash||cert.Multipliers.Length!=m.Rows.Length)throw new FormatException("certificate identity");
    var structure=BlockProof.Verify(m,cert.Plan,ct.Token)??throw new FormatException("partition");
    var y=cert.Multipliers.Select(s=>{if(string.IsNullOrEmpty(s)||s.Length>2500)throw new FormatException("number");var q=Q.Parse(s);if(q.ToString()!=s)throw new FormatException("canonical number");return q;}).ToArray();
    var result=BlockBound.Evaluate(m,cert.Plan,y,ct.Token);
    if(result.Status=="Declined")throw new FormatException("bound declined");
    Console.WriteLine(JsonSerializer.Serialize(new{status=result.Status,modelSha256=hash,structure,bound=result.Bound?.ToString(),objective=result.Objective?.ToString(),assignments=result.Assignments,producerInvoked=false}));return 0;
}
catch(Exception e) when(e is ArgumentException or FormatException or IOException or JsonException or OverflowException or DivideByZeroException or NullReferenceException or OperationCanceledException)
{
    Console.WriteLine(JsonSerializer.Serialize(new{status="Rejected",reason=e.GetType().Name}));return 1;
}
