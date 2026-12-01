# Standalone engine (phase 6, research — not connected to production)

`request (wowdi.engine.request/1) → validate input → identify family → select strategy → build model → run engines →
independent exact verification → certified bound / gap → verdict → store artifacts (SHA-256 manifest) →
recommendation that always requires human review`.

| Family | Intake contract | Strategies | Verifier | Certified bound |
|---|---|---|---|---|
| `factory` | `wowdi.engine.factory-plan/1` (`FactoryData.cs`; provenance per demand figure) | (l,S)-cut rounds + HiGHS MIP; departmental rule plan as fallback | exact sparse verifier on the ORIGINAL model | safe bound on LP duals of the (l,S)-tightened model |
| `flowshop` | jobs × machines matrix | NEH + Iterated Greedy; branch and bound when a proof is required | permutation + makespan recursion | two-machine bound / exhaustive B&B |
| `vrptw` | Solomon-like nodes | ALNS | coverage, capacity, windows, recomputed distances | ng-route Lasdon bound, independently re-priced |
| `lot-sizing` | CLST matrices | Lagrangian + Wagner-Whitin | exact sparse verifier | Lagrangian bound with checked potentials |
| `jobshop` | routes × durations | CP-SAT (state of the art); abstains on proofs above ~400 operations | precedence + machine non-overlap | one-machine preemptive bound |
| `roster` | need, costs, availability, day limit, explicit shortage penalty | CP-SAT; greedy as verified fallback candidate | every rule + cost | exact LP safe bound (proves optimality when tight) |

Verdicts: Invalid, ToleranceFeasible, ExactFeasible, CertifiedGap, ProvenOptimal, ProvenInfeasible,
NoSolutionWithinResources, OutOfScope, plus the request-level InputRejected. Unsupported families or data outside a
handler's certified route give OutOfScope (the engine abstains instead of guessing). Missing, negative, duplicate or
inconsistent data, unknown provenance, missing sources, or mixed currencies are rejected with reasons; no value is
ever invented. Stop rule: ProofOnly.

The request/result documents are **test contracts**. Future mapping (not implemented, no shared contract changed):
factory data ↔ the team's Factory source admission / UDIR; strategies ↔ Solver.Contracts adapters (S02/S03 after R07);
verdicts ↔ Verification.Evidence classes; selection ↔ Solver.Planning/X09.

`dotnet run --project research/Engine/Cli -c Release -- selftest <store> [solomon-file]`
