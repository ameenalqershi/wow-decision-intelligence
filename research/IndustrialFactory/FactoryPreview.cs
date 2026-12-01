using System.Text.Json;
internal static class FactoryPreview
{
    internal static void Run(string input)
    {
        try
        {
            var (f,h)=FactoryTransport.Input(input);
            var r=FactoryProducer.Solve(f);
            FactoryVerifier.Replay(f,r);
            Console.WriteLine(JsonSerializer.Serialize(new FactoryEnvelope(FactoryTransport.Profile,h,r),FactoryTransport.Options));
        }
        catch(Exception e)when(e is JsonException or ArgumentException or FormatException or InvalidOperationException)
        {Console.WriteLine("{\"status\":\"Rejected\",\"reason\":\"invalid input or proof\"}");Environment.ExitCode=2;}
        catch(NotSupportedException)
        {Console.WriteLine("{\"status\":\"Unsupported\",\"reason\":\"profile or resource budget\"}");Environment.ExitCode=3;}
        catch(Exception e)when(e is IOException or UnauthorizedAccessException or OverflowException)
        {Console.WriteLine("{\"status\":\"Failed\",\"reason\":\"input or arithmetic failure\"}");Environment.ExitCode=4;}
    }
}
