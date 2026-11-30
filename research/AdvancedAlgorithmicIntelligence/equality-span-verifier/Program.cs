using AdvancedResearch.Dominance;
using AdvancedResearch.Span;
using AdvancedResearch.Rank;
using System.Text.Json;
try
{
    if(args.Length!=3)throw new ArgumentException("model certificate trusted-sha256");
    using var budget=new CancellationTokenSource(TimeSpan.FromSeconds(10));
    var bytes=ProofWire.Read(args[0]);string hash=ProofWire.Hash(bytes);
    if(hash!=args[2])throw new FormatException("source hash");
    var m=ProofWire.Model(ProofWire.Decode<WireModel>(bytes));
    var cert=ProofWire.Decode<WireSpan>(ProofWire.Read(args[1]));
    var p=SpanWire.Plan(cert,hash);
    if(!SpanProof.Verify(m,p,budget.Token))throw new FormatException("invalid combination");
    RankReceipt? rank=null;
    if(cert.Minor is {} minor)rank=SpanRank.Verify(m,p,minor,budget.Token)??throw new FormatException("invalid rank certificate");
    Console.WriteLine(JsonSerializer.Serialize(new{status=p.Contradiction is null?"VerifiedReduction":"ProvenInfeasible",modelSha256=hash,removed=p.Reductions.Length,rank,producerInvoked=false}));
    return 0;
}
catch(Exception ex) when(ex is ArgumentException or FormatException or IOException or JsonException or OverflowException or DivideByZeroException or NullReferenceException or OperationCanceledException)
{
    Console.WriteLine(JsonSerializer.Serialize(new{status="Rejected",reason=ex.GetType().Name}));return 1;
}
