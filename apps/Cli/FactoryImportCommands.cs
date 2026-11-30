using System.CommandLine;
using System.Text.Json;
using WowDi.Contracts;
using WowDi.Uadie.Factory.Adapter;
using WowDi.Uadie.Factory.Verification;

namespace WowDi.Cli;
internal static class FactoryImportCommands
{
    internal static void Register(RootCommand root,CommandOptions options,TextWriter output,TextWriter error)
    {
        var model=new Command("model","Import or independently validate a local factory production model.");
        var import=new Command("import","Compile a two-period factory JSON or CSV source into UDIR.");
        var check=new Command("verify-source","Verify a UDIR model against the exact original factory source.");
        Register(import,false);Register(check,true);
        model.Subcommands.Add(import);model.Subcommands.Add(check);root.Subcommands.Add(model);
        void Register(Command command,bool verify)
        {
            var source=new Argument<string>("source"){Description="Original UTF-8 factory JSON or versioned CSV."};
            var dest=new Option<string>(verify?"--model":"--output"){Required=true,Description=verify?"Existing UDIR file.":"New UDIR file; never overwritten."};
            command.Arguments.Add(source);command.Options.Add(dest);
            command.SetAction((parsed,ct)=>{
                var writer=new CliOutput(output,error,options.Read(parsed));string name="model "+command.Name;
                try
                {
                    ct.ThrowIfCancellationRequested();var raw=FactoryWire.ReadBounded(parsed.GetValue(source)!,FactorySourceAdmission.MaximumBytes);
                    string target=parsed.GetValue(dest)!;byte[] udir;
                    if(verify){udir=FactoryWire.ReadBounded(target,1024*1024);FactorySourceAdmission.VerifyMapping(raw,udir,ct);}
                    else
                    {
                        udir=FactorySourceImport.Compile(raw,ct);
                        string path=Path.GetFullPath(target),staged=path+".tmp-"+Guid.NewGuid().ToString("N");
                        try
                        {
                            using(var f=new FileStream(staged,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                            {if(!OperatingSystem.IsWindows())File.SetUnixFileMode(staged,UnixFileMode.UserRead|UnixFileMode.UserWrite);f.Write(udir);f.Flush(true);}
                            ct.ThrowIfCancellationRequested();File.Move(staged,path,false);
                        }
                        finally{if(File.Exists(staged))File.Delete(staged);}
                    }
                    writer.WriteResult(name,new Dictionary<string,string?>{{"status",verify?"Verified":"Imported"},{"sourceSha256",FactoryProfile.Hash(raw)},{"modelSha256",FactoryProfile.Hash(udir)},{"mappingVerified","true"}},"Factory source mapping verified.");return Task.FromResult(0);
                }
                catch(Exception e)when(e is ContractException or JsonException or ArgumentException or InvalidOperationException or NotSupportedException or FormatException or OverflowException)
                {writer.WriteResult(name,new Dictionary<string,string?>{{"status","Rejected"},{"diagnostic",e is ContractException c?c.Code:"factory.source.invalid"}},"Factory source or model rejected.");return Task.FromResult((int)(verify?CliExitCode.VerificationFailed:CliExitCode.Usage));}
                catch(Exception e)when(e is IOException or UnauthorizedAccessException)
                {writer.WriteResult(name,new Dictionary<string,string?>{{"status","Failed"},{"diagnostic","factory.source.io"}},"Source unavailable or output already exists.");return Task.FromResult((int)CliExitCode.InfrastructureFailure);}
            });
        }
    }
}
