using System.Text.Json;
if(args.Length!=3){Console.Error.WriteLine("source receipt trusted-raw-sha");return 2;}
try{FactoryTransport.Verify(args[0],args[1],args[2]);Console.WriteLine("{\"verified\":true,\"producerInvoked\":false,\"nativeSolver\":false,\"independentDynamicProofRecomputed\":true}");return 0;}
catch(Exception e)when(e is JsonException or ArgumentException or FormatException or InvalidOperationException or NotSupportedException or IOException or UnauthorizedAccessException or OverflowException)
{Console.WriteLine("{\"verified\":false}");return 1;}
