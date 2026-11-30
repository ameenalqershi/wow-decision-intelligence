using System.CommandLine;
using System.Text;
using System.Text.Json;
using WowDi.IndustrialPlanning;
using WowDi.Verification.Evidence;
using WowDi.Contracts;
using WowDi.Runtime.Governance;
using WowDi.Solver.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace WowDi.Cli;

internal static class IndustrialStudyCommands
{
    internal static void Register(RootCommand root, CommandOptions shared, TextWriter output, TextWriter error)
    {
        var study = new Command("study","Assess, optimize and independently replay a dated industrial planning study.");
        root.Subcommands.Add(study);
        PreciseScheduleCommands.Register(study,shared,output,error);
        JointCommands.Register(study,shared,output,error);
        JointPolicyCommands.Register(study,shared,output,error);
        LexCommands.Register(study,shared,output,error);
        ParetoCommands.Register(study,shared,output,error);
        LinkedMemoryCommands.Register(study,shared,output,error);
        LinkedSnapshotCommands.Register(study,shared,output,error);
        LinkedAuthorityCommands.Register(study,shared,output,error);
        LinkedLedgerCommands.Register(study,shared,output,error);
        LinkedSolverMemoryCommands.Register(study,shared,output,error);
        LinkedCheckpointCommands.Register(study,shared,output,error);
        AdvancedEvidenceCommands.Register(study,shared,output,error);
        foreach (string name in new[] { "assess","solve","verify","compare","scenario","import-csv","import-erp","solve-erp","verify-erp","report","archive","replay","risk" })
        {
            var command = new Command(name,name switch
            {
                "scenario" => "Apply one or more operational changes to an exact baseline revision.",
                "risk" => "Compute certified perfect-recourse scenario risk intervals.",
                "assess" => "Report exact demand and missing fields for feasibility and cost studies.",
                "solve" => "Generate and verify a plan or an infeasibility witness.",
                "verify" => "Replay evidence against the original source without running a solver.",
                "solve-erp" => "Import exact ERP bytes and solve with source-bound evidence.",
                "verify-erp" => "Reimport ERP bytes and replay evidence without a solver.",
                "report" => "Replay evidence and report dated activity quantities and flows.",
                "archive" => "Verify and save an industrial study in the local S10 evidence store.",
                "replay" => "Reopen an S10 study and verify against the original source.",
                "compare" => "Replay two scenario revisions and report changes by department, resource and order.",
                _ => "Normalize CSV or XLSX exports using a column-mapping manifest."
            });
            var source = new Argument<string>("source") { Description = name is "import-csv" or "import-erp" or "solve-erp" or "verify-erp" ? "ERP mapping manifest." : "Industrial planning source JSON." };
            command.Arguments.Add(source);
            var evidence = new Option<string>("--evidence") { Required = name is "solve" or "verify" or "compare" or "solve-erp" or "verify-erp" or "report" or "archive" };
            var revised = new Option<string>("--revised") { Required = true };
            var revisedEvidence = new Option<string>("--revised-evidence") { Required = true };
            var destination = new Option<string>("--output") { Required = true };
            var changes = new Option<string>("--changes") { Required = true };
            var goal = new Option<string>("--goal") { DefaultValueFactory = _ => "min-cost", Description = "min-cost, min-net-cost, min-fefo, min-metric:<id> or feasibility." };
            var seconds = new Option<int>("--seconds") { DefaultValueFactory = _ => 30, Description = "Native search budget, 1–3600 seconds." };
            var database=new Option<string>("--database"){Required=true,Description="Local industrial evidence SQLite file."};
            var tenant=new Option<string>("--tenant"){Required=true,Description="Explicit trusted tenant scope."};
            var runId=new Option<string>("--run-id"){Required=true};
            var evidenceId=new Option<string>("--evidence-id"){Required=true};
            var baselineSource=new Option<string?>("--baseline"){Description="Original baseline for a derived scenario."};
            var scenarioPatch=new Option<string?>("--patch"){Description="Original scenario patch."};
            var baselineErp=new Option<bool>("--baseline-erp"){Description="Baseline is an ERP mapping manifest."};
            var erp=new Option<bool>("--erp"){Description="Source is the original ERP mapping manifest, not normalized JSON."};
            if(name is "archive" or "replay")
            {
                command.Options.Add(database);command.Options.Add(tenant);command.Options.Add(runId);command.Options.Add(erp);command.Options.Add(baselineSource);command.Options.Add(scenarioPatch);command.Options.Add(baselineErp);
                if(name=="replay")command.Options.Add(evidenceId);
            }
            if (evidence.Required) command.Options.Add(evidence);
            if (name is "solve" or "solve-erp") { command.Options.Add(goal); command.Options.Add(seconds); }
            var governed=new Option<bool>("--governed"){Description="Use isolated solve and independent verification workers."};
            var memory=new Option<int>("--memory-limit"){DefaultValueFactory=_=>256,Description="Governed worker memory in MiB (64–768)."};
            var trustedTenant=new Option<string?>("--trusted-tenant"){Description="Trusted local tenant for governed execution."};
            var governedRun=new Option<string?>("--execution-id"){Description="Explicit local execution identity."};
            if(name is "solve" or "solve-erp" or "verify" or "verify-erp")
            {
                command.Options.Add(governed);command.Options.Add(memory);command.Options.Add(trustedTenant);command.Options.Add(governedRun);
                if(name is "verify" or "verify-erp")command.Options.Add(seconds);
            }
            if (name == "compare") { command.Options.Add(revised); command.Options.Add(revisedEvidence); }
            if (name is "import-csv" or "import-erp" or "scenario") command.Options.Add(destination);
            if (name is "scenario" or "risk") command.Options.Add(changes);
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
                    bool isErp=name is "solve-erp" or "verify-erp" || (name is "archive" or "replay" && args.GetValue(erp));
                    byte[] original=isErp?ErpImport.Import(path,token):StudyWire.ReadFile(path);
                    if((name is "solve" or "solve-erp" or "verify" or "verify-erp") && args.GetValue(governed))
                    {
                        var t=args.GetValue(trustedTenant);var id=args.GetValue(governedRun);
                        if(string.IsNullOrWhiteSpace(t)||string.IsNullOrWhiteSpace(id))throw new StudyException("Governed execution requires --trusted-tenant and --execution-id.");
                        using var host=CliApplication.CreateHost();var config=host.Services.GetRequiredService<IConfiguration>();
                        string Get(string key)=>config[key]??"";
                        var deployment=new IndustrialDeployment(string.Equals(Get("UADIE_ENABLED"),"true",StringComparison.OrdinalIgnoreCase),
                            Get("UADIE_DOTNET"),Get("UADIE_BOOTSTRAP"),Get("UADIE_WORKER"),Get("UADIE_CGROUP"));
                        var budget=new WorkerBudget(1,(long)args.GetValue(memory)*1024*1024,TimeSpan.FromSeconds(args.GetValue(seconds)));
                        return RunGoverned();
                        async Task<int> RunGoverned()
                        {
                            var result=await new GovernedStudy(deployment).ExecuteAsync(original,args.GetValue(evidence)!,t,id,
                                name is "verify" or "verify-erp"?"min-cost":args.GetValue(goal)!,budget,name is "verify" or "verify-erp",token);
                            return await Report(result.Status,result,result.Termination==Termination.Cancelled?(int)CliExitCode.Cancelled:
                                result.Termination!=Termination.Completed?(int)CliExitCode.InfrastructureFailure:
                                result.Status=="Rejected"?(int)(name is "verify" or "verify-erp"?CliExitCode.VerificationFailed:CliExitCode.Usage):
                                result.Status is "ProvenOptimal" or "ProvenInfeasible" or "CertifiedGap" or "VerifiedFeasible"?0:(int)CliExitCode.Unsupported);
                        }
                    }
                    var input=IndustrialStudy.Read(original);
                    if(name is "archive" or "replay")
                    {
                        var data=StudyWire.Decode<StudyData>(original);
                        if(data.ErpOrigin is not null&&!isErp)throw new StudyException("Use --erp with the original mapping and files for ERP-derived evidence.");
                        if(data.ScenarioOrigin is not null)
                        {
                            var baselinePath=args.GetValue(baselineSource);var patchPath=args.GetValue(scenarioPatch);
                            if(baselinePath is null||patchPath is null)throw new StudyException("Supply the original --baseline and --patch to replay scenario lineage.");
                            byte[] baselineBytes=args.GetValue(baselineErp)?ErpImport.Import(baselinePath,token):StudyWire.ReadFile(baselinePath);
                            var parent=StudyWire.Decode<StudyData>(baselineBytes);
                            if(parent.ScenarioOrigin is not null||parent.ErpOrigin is not null&&!args.GetValue(baselineErp))
                                throw new StudyException("Nested scenario lineage or normalized ERP baseline is not admitted.");
                            var patch=StudyWire.Decode<ScenarioPatch>(StudyWire.ReadFile(patchPath));
                            if(!StudyScenarios.Apply(IndustrialStudy.Read(baselineBytes),patch,token).AsSpan().SequenceEqual(original))
                                throw new StudyException("Scenario source differs from the original baseline and patch.");
                        }
                        else if(args.GetValue(baselineSource) is not null||args.GetValue(scenarioPatch) is not null||args.GetValue(baselineErp))
                            throw new StudyException("Baseline arguments require derived scenario lineage.");
                        string trusted=args.GetValue(tenant)!,archiveRun=args.GetValue(runId)!;
                        if(trusted!=data.TenantId)throw new StudyException("Tenant scope mismatch.");
                        if(name=="archive")
                        {
                            var record=IndustrialStudyEvidence.Capture(trusted,archiveRun,original,StudyWire.ReadFile(args.GetValue(evidence)!),token);
                            var key=new SqliteIndustrialEvidenceStore(args.GetValue(database)!).Save(trusted,record,token);
                            return Report(record.Verdict.Status,new{key,record.Manifest,record.Verdict});
                        }
                        if(!File.Exists(args.GetValue(database)!))throw new StudyException("Evidence store not found.");
                        var expected=new IndustrialEvidenceKey(trusted,data.ModelId,data.RevisionId,archiveRun,args.GetValue(evidenceId)!);
                        var restored=new SqliteIndustrialEvidenceStore(args.GetValue(database)!).Find(trusted,expected,original,token)
                            ??throw new StudyException("Evidence not found in this scope.");
                        return Report(restored.Verdict.Status,new{key=restored.Key,restored.Manifest,restored.Verdict});
                    }
                    if(name=="risk")
                    {
                        var risk=StudyWire.Decode<RiskManifest>(StudyWire.ReadFile(args.GetValue(changes)!));
                        var assessment=ScenarioRisk.Assess(input,risk,token);return Report(assessment.Status,assessment);
                    }
                    if (name == "scenario")
                    {
                        var patch = StudyWire.Decode<ScenarioPatch>(StudyWire.ReadFile(args.GetValue(changes)!));
                        var bytes = StudyScenarios.Apply(input,patch,token);
                        StudyWire.SaveNew(args.GetValue(destination)!,bytes,token);
                        return Report("Applied",new { baseSha256=input.SourceSha256, sourceSha256=StudyWire.Hash(bytes), patch.RevisionId });
                    }
                    if (name == "assess") return Report("Assessed",new { input.SourceSha256, input.Readiness });
                    if (name is "verify" or "verify-erp" or "report")
                    {
                        var witness=Witness(args.GetValue(evidence)!);
                        if(name=="report"){var report=StudyReport.Build(input,witness,token);return Report(report.Verdict.Status,report);}
                        var result = StudyVerifier.Verify(input,witness,token);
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
                    return Report(run.Status,new { run.Method, run.Result, run.Missing, input.SourceSha256,run.Reduction },
                        run.Evidence is null ? (int)CliExitCode.Unsupported : 0);
                }
                catch (ContractException ex) { return Report("Rejected",new { reason=ex.Code },(int)CliExitCode.VerificationFailed); }
                catch (Microsoft.Data.Sqlite.SqliteException) { return Report("Failed",new { reason="Local evidence store error." },(int)CliExitCode.InfrastructureFailure); }
                catch (StudyException ex)
                {
                    return Report("Rejected",new { reason = ex.Message },(int)(name is "compare" or "verify" or "verify-erp" or "report" or "archive" or "replay" ? CliExitCode.VerificationFailed : CliExitCode.Usage));
                }
                catch (Exception ex) when (ex is JsonException or FormatException or ArithmeticException)
                {
                    return Report("Rejected",new { reason = "Invalid document or exact-number limit." },
                        (int)(name is "compare" or "verify" or "verify-erp" or "report" or "archive" or "replay" ? CliExitCode.VerificationFailed : CliExitCode.Usage));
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
