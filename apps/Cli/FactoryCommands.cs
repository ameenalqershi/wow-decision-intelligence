using System.CommandLine;
using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WowDi.Runtime.Governance;
using WowDi.Solver.Contracts;
using WowDi.Uadie.Factory.Runtime;
using WowDi.Uadie.Factory.Verification;

namespace WowDi.Cli;
internal static class FactoryCommands
{
    internal static void Register(RootCommand root,CommandOptions options,TextWriter output,TextWriter error)
    {
        var solve=new Command("solve","Optimize an admitted local UDIR model.");
        Configure(solve,false);
        root.Subcommands.Add(solve);
        var decision=new Command("decision","Inspect and independently verify decision evidence.");
        var verify=new Command("verify","Replay saved evidence against the original UDIR revision.");
        Configure(verify,true);
        var decisionExplain=new Command("explain","Explain the independently verified decision and proof scope.");
        Configure(decisionExplain,true,"decision explain");
        decision.Subcommands.Add(verify);decision.Subcommands.Add(decisionExplain);root.Subcommands.Add(decision);
        var evidenceGroup=new Command("evidence","Inspect or export verified local evidence.");
        var inspect=new Command("inspect","Inspect evidence only after replay against its original model.");
        var export=new Command("export","Verify and atomically export evidence to a new file.");
        Configure(inspect,true,"evidence inspect");Configure(export,true,"evidence export",true);
        evidenceGroup.Subcommands.Add(inspect);evidenceGroup.Subcommands.Add(export);root.Subcommands.Add(evidenceGroup);
        var solver=new Command("solver","Discover local solver capabilities.");
        var list=new Command("list","List registered and unavailable solvers.");
        var capabilities=new Command("capabilities","Report declared solver capabilities.");
        foreach(var c in new[]{list,capabilities})
        {
            c.SetAction((parsed,token)=>{
                token.ThrowIfCancellationRequested();
                var d=Deployment();
                var fields=new Dictionary<string,string?>{{"solver",FactoryProfile.Identity.SolverId},{"version",FactoryProfile.Identity.Version},
                    {"runtime",FactoryProfile.Identity.RuntimeId},{"profile",FactoryProfile.Id},{"status",d.Enabled?"OptIn":"Disabled"},
                    {"domains","integer,rational"},{"bounds","exact optimum or independently proven infeasible"},{"deployment","Linux delegated cgroup; internal preview"}};
                Write(c.Name,fields,options.Read(parsed));return Task.FromResult(0);
            });
            solver.Subcommands.Add(c);
        }
        root.Subcommands.Add(solver);
        void Configure(Command c,bool verifyOnly,string? displayCommand=null,bool exportEvidence=false)
        {
            var model=new Argument<string>("model"){Description="Original UDIR JSON document."};
            var evidence=new Option<string>("--evidence"){Description=verifyOnly?"Saved evidence file to verify.":"New evidence file (never overwritten).",Required=true};
            var exportPath=new Option<string?>("--output"){Description="New output file for verified evidence.",Required=exportEvidence};
            var run=new Option<string?>("--run-id"){Description="Trusted run identity; required for independent verification."};
            var backend=new Option<string>("--solver"){Description="Opt-in solver: auto or uadie-factory.",DefaultValueFactory=_=>"auto"};
            backend.AcceptOnlyFromAmong("auto","uadie-factory");
            var time=new Option<int>("--time-limit"){Description="Total deadline, in seconds.",DefaultValueFactory=_=>30};
            var memory=new Option<int>("--memory-limit"){Description="Worker memory cap, in MiB.",DefaultValueFactory=_=>256};
            var dry=new Option<bool>("--dry-run"){Description="Check admission and planning without starting a worker."};
            var incremental=new Option<bool>("--incremental"){Description="Try bounded repair of a verified prior plan, with full fallback."};
            var previousModel=new Option<string?>("--previous-model"){Description="Original UDIR of the prior revision."};
            var previousEvidence=new Option<string?>("--previous-evidence"){Description="Saved evidence of the prior run."};
            var previousRun=new Option<string?>("--previous-run-id"){Description="Explicit trusted prior run identity."};
            var explain=new Option<bool>("--explain"){Description="Show verified objective, bound and evidence summary."};
            c.Arguments.Add(model);
            foreach(var o in new Option[]{evidence,run,time,memory})c.Options.Add(o);
            if(!verifyOnly)foreach(var o in new Option[]{backend,dry,incremental,explain,previousModel,previousEvidence,previousRun})c.Options.Add(o);
            if(exportEvidence)c.Options.Add(exportPath);
            c.SetAction(async(parsed,token)=>{
                var opts=options.Read(parsed);
                string? runId=parsed.GetValue(run);
                string command=displayCommand??(verifyOnly?"decision verify":"solve");
                var writer=new CliOutput(output,error,opts);
                if(verifyOnly&&string.IsNullOrEmpty(runId)||parsed.GetValue(time) is <1 or >120||parsed.GetValue(memory) is <64 or >768)
                {writer.WriteResult(command,new Dictionary<string,string?>{{"status","Rejected"},{"diagnostic","factory.arguments"}},"Invalid run identity or budget.");return (int)CliExitCode.Usage;}
                FactoryRevisionRequest? revision=null;
                if(!verifyOnly)
                {
                    var priorModel=parsed.GetValue(previousModel);var priorEvidence=parsed.GetValue(previousEvidence);var priorRun=parsed.GetValue(previousRun);
                    if(parsed.GetValue(incremental))
                    {
                        if(string.IsNullOrWhiteSpace(priorModel)||string.IsNullOrWhiteSpace(priorEvidence)||string.IsNullOrWhiteSpace(priorRun)||parsed.GetValue(dry))
                        {writer.WriteResult(command,new Dictionary<string,string?>{{"status","Rejected"},{"diagnostic","factory.incrementalArguments"}},"Incremental solve requires prior model, evidence and run identity; dry-run is not supported for this path.");return (int)CliExitCode.Usage;}
                        revision=new(priorModel,priorEvidence,priorRun);
                    }
                    else if(priorModel is not null||priorEvidence is not null||priorRun is not null)
                    {writer.WriteResult(command,new Dictionary<string,string?>{{"status","Rejected"},{"diagnostic","factory.incrementalArguments"}},"Prior options require --incremental.");return (int)CliExitCode.Usage;}
                }
                runId??=Guid.NewGuid().ToString("N");
                var deployment=Deployment();
                var runtime=new FactoryRuntime(deployment);
                var budget=new WorkerBudget(1,(long)parsed.GetValue(memory)*1024*1024,TimeSpan.FromSeconds(parsed.GetValue(time)));
                var progress=TerminalCapabilities.Detect(error,opts,error:true);
                if(progress.Interactive)new TerminalPresenter(error,progress).WriteStage(new StageEvent("factory",verifyOnly?"Verifying original model and evidence":"Admitting model and planning execution",StageState.Started));
                FactoryOutcome r=exportEvidence?await runtime.ExportAsync(parsed.GetValue(model)!,parsed.GetValue(evidence)!,parsed.GetValue(exportPath)!,runId,budget,token)
                    :verifyOnly?await runtime.VerifyAsync(parsed.GetValue(model)!,parsed.GetValue(evidence)!,runId,budget,token)
                    :await runtime.SolveAsync(parsed.GetValue(model)!,parsed.GetValue(evidence)!,runId,budget,parsed.GetValue(dry),token,revision);
                var fields=new Dictionary<string,string?>{{"solver",FactoryProfile.Identity.SolverId},{"runId",runId},{"status",r.Status},
                    {"termination",r.Termination.ToString()},{"diagnostic",r.Diagnostic},{"objective",r.Verification?.Objective},
                    {"bound",r.Verification?.Bound},{"constraintsChecked",r.Verification?.CheckedConstraints.ToString(CultureInfo.InvariantCulture)},{"absoluteGap",r.Verification?.Status==MathematicalStatus.Optimal?"0":null},
                    {"relativeGap",r.Verification?.Status==MathematicalStatus.Optimal?"0":null},{"unit",r.Verification?.Unit},
                    {"rawSha256",r.Scope?.RawSha256},{"semanticSha256",r.Verification?.SemanticSha256},{"evidenceSha256",r.Verification?.EvidenceSha256},{"verified",r.Verification is null?"false":"true"},
                    {"saved",r.Saved?"true":"false"},{"elapsedMs",r.ElapsedMs.ToString(CultureInfo.InvariantCulture)},
                    {"workerPeakBytes",r.WorkerPeakBytes?.ToString(CultureInfo.InvariantCulture)},{"hostPeakBytes",r.HostPeakBytes.ToString(CultureInfo.InvariantCulture)},
                    {"cleanupConfirmed",r.CleanupConfirmed?"true":"false"},{"workersStarted",r.WorkersStarted.ToString(CultureInfo.InvariantCulture)}};
                if(r.RevisionMode is {} mode){fields["revisionMode"]=mode;fields["reusedProducts"]=r.ReusedProducts?.ToString(CultureInfo.InvariantCulture);fields["reoptimizedProducts"]=r.ReoptimizedProducts?.ToString(CultureInfo.InvariantCulture);}
                if(r.Verification is {} v){fields["evidenceStrength"]="IndependentExactProof";fields["verifierVersion"]=v.VerifierVersion;fields["verifierArtifactSha256"]=v.VerifierArtifactSha256;
                    if(command=="decision explain"||(!verifyOnly&&parsed.GetValue(explain)))fields["explanation"]=v.Status==MathematicalStatus.Optimal?"Every original constraint and domain was checked; the independently proven bound equals the original objective. No baseline savings asserted.":"Independent verification proves no plan satisfies the admitted original constraints.";
                }
                if(r.Verification?.Incumbent is {} x)fields["plan"]=JsonSerializer.Serialize(x.OrderBy(k=>k.Key,StringComparer.Ordinal).ToDictionary(k=>k.Key,k=>k.Value));
                Write(command,fields,opts);
                return r.Termination==Termination.Cancelled?(int)CliExitCode.Cancelled:
                    r.Status is "Optimal" or "Infeasible" or "Planned"?0:
                    r.Status=="Unsupported"?(int)CliExitCode.Unsupported:
                    r.Status=="Rejected"?(int)(verifyOnly?CliExitCode.VerificationFailed:CliExitCode.Usage):
                    (int)CliExitCode.InfrastructureFailure;
            });
        }
        void Write(string command,Dictionary<string,string?> fields,CliOutputOptions opts)
        {
            var caps=TerminalCapabilities.Detect(output,opts);
            if(caps.Interactive)new TerminalPresenter(output,caps).WriteTable("WOW DI · "+command,fields);
            else new CliOutput(output,error,opts).WriteResult(command,fields,string.Join(Environment.NewLine,fields.Select(x=>$"{TerminalPresenter.SafeText(x.Key)}: {TerminalPresenter.SafeText(x.Value??"Unknown")}")));
        }
    }
    private static FactoryDeployment Deployment()
    {
        using var host=CliApplication.CreateHost();
        var config=host.Services.GetRequiredService<IConfiguration>();
        string Get(string key)=>config[key]??"";
        return new(string.Equals(Get("UADIE_ENABLED"),"true",StringComparison.OrdinalIgnoreCase),
            Get("UADIE_DOTNET"),Get("UADIE_BOOTSTRAP"),Get("UADIE_WORKER"),Get("UADIE_CGROUP"));
    }
}
