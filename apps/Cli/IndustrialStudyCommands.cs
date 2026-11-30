using System.CommandLine;
using System.Text;
using System.Text.Json;
using WowDi.IndustrialPlanning;

namespace WowDi.Cli;

internal static class IndustrialStudyCommands
{
    internal static void Register(RootCommand root, CommandOptions shared, TextWriter output, TextWriter error)
    {
        var study = new Command("study","Assess, optimize and independently replay a dated industrial planning study.");
        root.Subcommands.Add(study);
        foreach (string name in new[] { "assess","solve","verify","compare","scenario","import-csv","import-erp" })
        {
            var command = new Command(name,name switch
            {
                "scenario" => "Apply one or more operational changes to an exact baseline revision.",
                "assess" => "Report exact demand and missing fields for feasibility and cost studies.",
                "solve" => "Generate and verify a plan or an infeasibility witness.",
                "verify" => "Replay evidence against the original source without running a solver.",
                "compare" => "Replay two scenario revisions and report changes by department, resource and order.",
                _ => "Normalize CSV or XLSX exports using a column-mapping manifest."
            });
            var source = new Argument<string>("source") { Description = name is "import-csv" or "import-erp" ? "ERP mapping manifest." : "Industrial planning source JSON." };
            command.Arguments.Add(source);
            var evidence = new Option<string>("--evidence") { Required = name is "solve" or "verify" or "compare" };
            var revised = new Option<string>("--revised") { Required = true };
            var revisedEvidence = new Option<string>("--revised-evidence") { Required = true };
            var destination = new Option<string>("--output") { Required = true };
            var changes = new Option<string>("--changes") { Required = true };
            var goal = new Option<string>("--goal") { DefaultValueFactory = _ => "min-cost", Description = "min-cost or feasibility." };
            var seconds = new Option<int>("--seconds") { DefaultValueFactory = _ => 30, Description = "Native search budget, 1–3600 seconds." };
            if (evidence.Required) command.Options.Add(evidence);
            if (name == "solve") { command.Options.Add(goal); command.Options.Add(seconds); }
            if (name == "compare") { command.Options.Add(revised); command.Options.Add(revisedEvidence); }
            if (name is "import-csv" or "import-erp" or "scenario") command.Options.Add(destination);
            if (name == "scenario") command.Options.Add(changes);
            study.Subcommands.Add(command);
            command.SetAction((args,token) =>
            {
                var writer = new CliOutput(output,error,shared.Read(args));
                string operation = "study " + name;
                Task<int> Report(string status, object details, int code = 0)
                {
                    string json = Encoding.UTF8.GetString(StudyWire.Encode(details));
                    writer.WriteResult(operation,new Dictionary<string,string?> { ["status"]=status, ["details"]=json },status + Environment.NewLine + json);
                    return Task.FromResult(code);
                }
                StudyEvidence Witness(string path) => StudyWire.Decode<StudyEvidence>(StudyWire.ReadFile(path));
                try
                {
                    token.ThrowIfCancellationRequested();
                    string path = args.GetValue(source)!;
                    if (name is "import-csv" or "import-erp")
                    {
                        var bytes = ErpImport.Import(path,token);
                        var imported = IndustrialStudy.Read(bytes);
                        StudyWire.SaveNew(args.GetValue(destination)!,bytes,token);
                        return Report("Imported",new { imported.SourceSha256, imported.Readiness });
                    }
                    var input = IndustrialStudy.Read(StudyWire.ReadFile(path));
                    if (name == "scenario")
                    {
                        var patch = StudyWire.Decode<ScenarioPatch>(StudyWire.ReadFile(args.GetValue(changes)!));
                        var bytes = StudyScenarios.Apply(input,patch,token);
                        StudyWire.SaveNew(args.GetValue(destination)!,bytes,token);
                        return Report("Applied",new { baseSha256=input.SourceSha256, sourceSha256=StudyWire.Hash(bytes), patch.RevisionId });
                    }
                    if (name == "assess") return Report("Assessed",new { input.SourceSha256, input.Readiness });
                    if (name == "verify")
                    {
                        var result = StudyVerifier.Verify(input,Witness(args.GetValue(evidence)!),token);
                        return Report(result.Status,result);
                    }
                    if (name == "compare")
                    {
                        var other = IndustrialStudy.Read(StudyWire.ReadFile(args.GetValue(revised)!));
                        var diff = StudyComparison.Compare(input,Witness(args.GetValue(evidence)!),other,Witness(args.GetValue(revisedEvidence)!),token);
                        return Report("Compared",diff);
                    }
                    var run = StudySolver.Solve(input,args.GetValue(goal)!,args.GetValue(seconds),token);
                    if (run.Evidence is not null) StudyWire.SaveNew(args.GetValue(evidence)!,StudyWire.Encode(run.Evidence),token);
                    return Report(run.Status,new { run.Method, run.Result, run.Missing, input.SourceSha256 },
                        run.Evidence is null ? (int)CliExitCode.Unsupported : 0);
                }
                catch (StudyException ex)
                {
                    return Report("Rejected",new { reason = ex.Message },(int)(name is "compare" or "verify" ? CliExitCode.VerificationFailed : CliExitCode.Usage));
                }
                catch (Exception ex) when (ex is JsonException or FormatException or ArithmeticException)
                {
                    return Report("Rejected",new { reason = "Invalid document or exact-number limit." },
                        (int)(name is "compare" or "verify" ? CliExitCode.VerificationFailed : CliExitCode.Usage));
                }
                catch (NotSupportedException ex) { return Report("Unsupported",new { reason = ex.Message },(int)CliExitCode.Unsupported); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return Report("Failed",new { reason = "Input unavailable or output could not be created." },(int)CliExitCode.InfrastructureFailure);
                }
            });
        }
    }
}
