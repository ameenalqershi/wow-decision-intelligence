using WowDi.Cli;
using var shutdown=new CancellationTokenSource();
ConsoleCancelEventHandler cancel=(_,e)=>{e.Cancel=true;shutdown.Cancel();};
Console.CancelKeyPress+=cancel;
try{return await CliApplication.RunAsync(args,Console.Out,Console.Error,shutdown.Token);}
finally{Console.CancelKeyPress-=cancel;}
