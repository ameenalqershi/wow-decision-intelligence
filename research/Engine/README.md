# Standalone engine (phases 6–7, research — not connected to production)

`request (wowdi.engine.request/1 + data manifest) → validate data and provenance → identify family → [supervisor: worker
process with its own limits] → select strategy → build model → run engines (incumbents journaled) → independent exact
verification (in the worker AND again in the supervisor) → certified bound / gap → verdict → evidence (SHA-256 manifest)
→ recommendation that always requires human review`.

| Family | Intake | Strategies (fallback) | Verifier | Certified bound |
|---|---|---|---|---|
| `factory` | `factory-plan/1` + per-row provenance | (l,S) cuts + HiGHS MIP warm-started by the rule plan (rule plan) | exact sparse verifier, ORIGINAL model | safe bound, LP duals of the cut model |
| `flowshop` | jobs × machines | NEH + IG; B&B for proofs (NEH) | permutation + makespan | two-machine bound / exhaustive B&B |
| `vrptw` | Solomon-like nodes | ALNS (short ALNS) | coverage, capacity, windows, distances | ng-route Lasdon bound, re-priced |
| `lot-sizing` | CLST matrices | Lagrangian + Wagner-Whitin (10 iterations) | exact sparse verifier | Lagrangian bound, checked potentials |
| `jobshop` | routes × durations | CP-SAT, dispatch rule as candidate (dispatch) | precedence + machine non-overlap | one-machine preemptive bound |
| `roster` | need, costs, availability, rules | CP-SAT, greedy as candidate (greedy) | every rule + cost | exact LP safe bound |
| `flexible-jobshop` | alternatives, setups, downtime, operators, dates, weights/limits | CP-SAT warm-started by ECT dispatch (ECT dispatch) | every rule incl. setups, downtime, operators, limits | job/workload (weighted) bound |

## Isolation (phase 7)
`Supervisor` runs each request in a worker process (`wowdi-engine worker <dir> <mode>`):
- limits per worker: wall deadline (budget + grace), CPU time, memory (Linux: tree RSS from /proc + .NET GC heap hard
  limit; Windows: Job Object with job memory limit and kill-on-close), disk quota, max concurrent workers;
- liveness: heartbeat every 200 ms (unresponsive → kill), stdout EOF (connection lost → kill), cancellation, whole
  process-tree kill and a leftover-process check after every worker;
- no result loss: handlers journal every improving incumbent (HiGHS/CP-SAT callbacks, IG/ALNS improvements, rule plans;
  SHA-256 per line + fsync); after a crash/kill/cancel the best journaled plan that passes the supervisor's exact check
  is used, otherwise a fallback strategy runs in a fresh worker; if that fails too the engine abstains;
- workers are untrusted: identity checked; every claimed plan re-verified; objective must equal the re-verified value;
  bound must not exceed it;
- restart: orphaned workers stop on their own (stdin EOF / job object); `RecoverIncomplete()` kills recorded survivors
  and finalises incomplete requests from their journals; request ids are single-use (evidence is immutable).

Fault injection (tests only, `WOWDI_ENGINE_FAULTS=1` set by the supervisor): crash-start, exit-silently,
hang-before-solve, hang-before-result, freeze, crash-after-incumbent, corrupt-journal, oom-managed, oom-native,
disk-fill, close-pipe, spawn-children, forge-objective, forge-bound, forge-plan, wrong-id, garbage-envelope; prefix
`both:` makes the fallback fail too.

## Data manifest (phase 7, all families)
Per table: source, version, unit, kind (actual / forecast / assumption), rows, recordedAt, validUntil; request-level
decision time and currency. Rejected with reasons: missing manifest/table, empty table, missing source/version,
incompatible or inconsistent units, missing/foreign/contradictory currency, truncated or padded tables, stale data,
data recorded after the decision time, forecasts without validity, unknown tables, assumption-based critical tables
(unless `allowAssumptions`), outliers > 1000 × median (unless `allowOutliers`), duplicated JSON fields.

Verdicts: Invalid, ToleranceFeasible, ExactFeasible, CertifiedGap, ProvenOptimal, ProvenInfeasible,
NoSolutionWithinResources, OutOfScope, plus the request-level InputRejected. Stop rule: ProofOnly.

```
dotnet run --project research/Engine/Cli -c Release -- selftest <store> [solomon-file]
dotnet run --project research/Engine/Cli -c Release -- supervise <store> <request.json>
dotnet run --project research/Engine/Cli -c Release -- stress <store> <requests> <seed> [parallel]
dotnet run --project research/Engine/Cli -c Release -- horizon <products> <weeks> <seed> <secondsPerWeek> [policies]
dotnet run --project research/Engine/Cli -c Release -- recover <store>
```
The request/result documents are test contracts; nothing here changes a shared contract or touches production.
