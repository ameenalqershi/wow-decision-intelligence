using AdvancedResearch.Dominance;
using System.Text.Json;
try
{
    if(args.Length!=3)throw new ArgumentException("model certificate expected-sha256");
    using var budget=new CancellationTokenSource(TimeSpan.FromSeconds(10));
    var source=ProofWire.Read(args[0]);var hash=ProofWire.Hash(source);
    if(hash!=args[2])throw new FormatException("source identity mismatch");
    var m=ProofWire.Model(ProofWire.Decode<WireModel>(source));
    var cert=ProofWire.Decode<WireCertificate>(ProofWire.Read(args[1]));
    var plan=ProofWire.Plan(cert,hash);
    if(!DominanceProof.Verify(m,plan,budget.Token))throw new FormatException("invalid implication or dependency");
    Console.WriteLine(JsonSerializer.Serialize(new {status="VerifiedReduction",modelSha256=hash,removed=plan.Length,producerInvoked=false}));
    return 0;
}
catch(Exception ex) when(ex is ArgumentException or FormatException or IOException or JsonException or OverflowException or DivideByZeroException or NullReferenceException or OperationCanceledException)
{
    Console.WriteLine(JsonSerializer.Serialize(new {status="Rejected",reason=ex.GetType().Name}));
    return 1;
}
