# Verification of the exported publication snapshot

The portable verify.sh was executed in the isolated publication checkout after
restoring the .NET project from the existing local NuGet cache (UADIE_NO_RESTORE=1).
Build succeeded with zero errors and zero warnings. The complete selected suite
exited 0; nine deterministic audits covered 4800 case runs (including 96 directed
medium cases), and eight exhaustive audit groups examined 3,472,021 candidate
assignments. The historical 96-case regression reproduced 74 prior closures and
22 new exact closures, with 96/96 reference agreement. The two actual MPS controls
reproduced max333/min0 (59,049 assignments each). Eight archived deadline groups
replayed 96 runs, 159 accepted checkpoints and 69 final independent proofs.
These are re-executed audits and evidence replay, not a fresh benchmark or all
historical experiments. Resource scope: CPU5, memory768MiB, Linux; the suite
completed in about47s including build.

- audit-summaries.jsonl: nine audit summaries, regression summary, eight replay summaries.
- mps-controls.jsonl: imported MPS control outcomes including the exact witness certificate.
