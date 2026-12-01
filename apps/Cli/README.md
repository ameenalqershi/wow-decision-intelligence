# WOW DI CLI automation contract

Build with .NET 10. Use `dotnet run --project apps/Cli -- version --format json` from the repository, or `wowdi version --format json` after installation (tracked separately in CLI12).

- `version` defaults to plain text; `--version` remains the standalone build identity flag.
- `--format text|json|csv` selects a single result on stdout. JSON is a CLI presentation envelope (contract `wowdi.cli.result`, version `1.0`, payload containing command and fields). Domain payload schemas remain the responsibility of their owning contracts. CSV uses a header and CRLF records with doubled quotes and quoted delimiters/newlines.
- `--non-interactive` disallows prompting; redirected input or output, quiet and machine formats also disallow prompts. `--no-color` and NO_COLOR disable ANSI styling; machine formats and redirected streams never use it. Current version commands do not prompt or use ANSI.
- `--quiet` suppresses progress and informational diagnostics, not failures. `--verbose` enables additional diagnostics on stderr; the two flags are mutually exclusive.
- Usage errors: 2; unsupported capability: 3; verification failure: 4; infrastructure failure: 5; user cancellation: 130; successful processing: 0. Help and completion emit human/protocol text rather than a result envelope.
- System.CommandLine's `[suggest]` protocol returns registered command/option candidates, e.g. `wowdi '[suggest]' ver`. It is compatible with the optional dotnet-suggest shell integration; install/activate it separately for your shell. It does not require a solver.
- CLI-owned child processes can use OwnedProcess.WaitAsync to cancel and terminate the process tree. The solver runtime owns worker admission, isolation and evidence; the actual optimization command's cancellation must be qualified in CLI05/RT03. No progress or results are invented.

## Local diagnostics

`doctor` and `health` inspect only local host configuration and, if requested with `--workspace DIRECTORY`, actual directory readability. They do not certify model, solver or server health. `config` reports the recognized configuration sources and always redacts values. `logs` inspects the host's logging provider count and diagnostic sink, never dumps arbitrary raw log content. Persistent runtime log storage is not configured by this host; it belongs to the runtime/operations implementation. All commands accept machine output formats. An inaccessible directory or invalid configuration returns 5 and an actionable diagnostic without exposing the supplied path or configuration content.

## Terminal presentation (CLI02)

The interactive human diagnostics use Spectre.Console 0.54.0 and the reference palette from docs/design/references/02-WOW-DI-CLI.svg. Window chrome and background are terminal-owned. Colors are capability-dependent. Narrow terminals wrap cells instead of clipping values. Redirected/noninteractive/quiet human results use plain text; machine formats remain the CLI11 contract. NO_COLOR suppresses styling. The renderer also exposes trees and measured stage progress for downstream CLI commands.

Progress events in the real doctor command are emitted immediately before/after local configuration loading and directory enumeration (or on their failure). No solver, time, memory or savings data is inferred. Unknown totals are explicitly indeterminate. The measured progress unit fixture is synthetic; actual solver-stage wiring and comparison with the solve reference require CLI05 and its engine dependencies.

## Industrial planning studies

Use `wowdi study assess|import-erp|scenario|solve|verify|compare` for multi-site, dated industrial studies with optional ERP fields, resource and budget constraints, and independent evidence replay. The [industrial planning guide](../../samples/IndustrialPlanning/README.ar.md) includes the schema, Excel and CSV mapping, a small order-only export, a complete factory and ten operational changes.
