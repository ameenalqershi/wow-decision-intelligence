# Standalone engine readiness (phase 6, 2026-12-01)

Production integration is **deliberately postponed** (owner's decision): nothing here is connected to the production
system or merged into `main`. Three measures are kept strictly separate.

## 1. Standalone-engine completion (the phase-6 primary measure)
18 acceptance criteria taken from the phase-6 brief, equal weight (each is a stated requirement; none is optional for a
standalone engine). Met = 1 (criterion satisfied, evidence linked), Partial = 0.5 (satisfied for part of the scope, gap
named), Not met = 0.

| # | Criterion | Status | Evidence | Gap |
|---|---|---|---|---|
| 1 | Sound data intake | Partial | factory-plan/1: strict JSON, 9 rejection classes, per-figure provenance, per-table sources (`FactoryData.cs`, selftest) | other families have shape/range validation but no provenance/source fields |
| 2 | Correct model building | Met | exact sparse models; certificate==model cross-check; UDIR bridge equivalence tests | — |
| 3 | Strong algorithms | Met | measured wins at equal budget: IG vs CP-SAT (Taillard), ALNS vs OR-Tools (Solomon), (l,S) cuts (plant), CP-SAT vs dispatch (job shop) | — |
| 4 | Target families supported | Partial | 6 families in the engine + LP/MIP research path | flexible job shop, multi-plant, multi-objective, uncertainty not built |
| 5 | Adaptive selection | Partial | deterministic rules + abstention; held-out tests; selector-plant study | learned layer showed no gain over the deterministic portfolio |
| 6 | Independent verification of every decision | Met | engine accepts only exactly verified candidates (every family) | — |
| 7 | Rejection of wrong/forged results | Met | 17 adversarial tests, request fuzzing, ISqrt/negation defects found and fixed | — |
| 8 | Sound certificates | Met | VIPR + cross-check (Linux and Windows), VRPTW re-pricing checker, (l,S) validity proofs, safe bounds | mutation scores of certificate code < 90 % |
| 9 | Large models | Met | CLST 10M nonzeros, 3 data seeds, gap ≤ 0.05 % | other families much smaller |
| 10 | Stability under data change | Met | SparseDiff: 3,000-case equivalence, identical verdicts at 1M/10M | — |
| 11 | Replanning | Met | 15/15 replans exactly feasible, past frozen; shadow year | — |
| 12 | Resource management | Partial | hard limits, process-tree kill, journaling in research harnesses (HiGHS, CP-SAT) | engine pipeline runs engines in-process (no per-engine worker isolation yet) |
| 13 | Safe failure handling | Partial | component exceptions -> NoSolution, master-LP failure handled, VIPR hang fixed | a native hang inside the in-process pipeline cannot be killed without worker isolation |
| 14 | No result loss | Partial | journaled incumbents + kill recovery measured in harnesses | not wired into the engine pipeline |
| 15 | Reproducibility | Met | seeds, frozen binaries, evidence JSONL, SHA-256 manifests per request | — |
| 16 | Target platforms | Met | research CI and exact tools on Linux and Windows (both green after the phase-6 fixes) | — |
| 17 | Integration interfaces ready | Partial | test contracts + mapping (`README.md`, `PRODUCTION-READINESS.md`) | no adapter implemented against Solver.Contracts (by decision) |
| 18 | Industrial simulation success | Partial | shadow year +22.4 % profit, service +5-9 pts, 0 unverified plans | 4-week horizon negative; lower plan stability |

**Standalone-engine completion = (10 × 1 + 8 × 0.5) / 18 = 14 / 18 = 77.8 %.**
Reaching 100 % would not exclude future errors and would not mean production integration or commercial readiness.

## 2. Research completion (same stage method as report 06)
S3 = the component's own tests pass in CI on Linux **and** Windows; S2 = verified research run on one platform.

| # | Component | Stage | Evidence |
|---|---|---|---|
| 1 | Exact sparse model + codec | S3 | ScaleStudy tests, research CI Linux+Windows |
| 2 | Independent exact verifier | S3 | ScaleStudy tests, research CI |
| 3 | Safe bound certificates | S3 | ScaleStudy tests, research CI |
| 4 | Exact LP proof (SoPlex oracle) | S2 | Linux only; SoPlex builds on Windows but the exact-LP path is not run there |
| 5 | SCIP exact + VIPR + model cross-check | S3 | exact-tools workflow: both test models proven on Linux and Windows |
| 6 | CLST Lagrangian | S3 | Decomposition tests in ScaleStudy suite + engine selftest (lot-sizing) on both OS |
| 7 | HiGHS C-API binding | S3 | engine selftest (factory) on both OS after the highs_wowdi fix |
| 8 | CP-SAT deadline / kill / journal | S2 | measured on Linux only; not in CI |
| 9 | Portfolio S08 | S3 | 39 tests, CI Ubuntu+Windows |
| 10 | Adaptive selector | S3 | Families tests on both OS |
| 11 | Flow shop family | S3 | Families tests + bench in CI |
| 12 | VRPTW family + certified bound | S3 | Families tests (bound <= brute force, checker tamper) on both OS |
| 13 | Plant model + (l,S) cuts + replanning | S3 | PlantCut tests (ScaleStudy) + engine factory selftest on both OS |
| 14 | Standalone engine pipeline | S3 | Engine tests + selftest on both OS |
| 15 | Job shop family | S3 | Families tests + engine selftest on both OS |
| 16 | Roster family + exact LP bound | S3 | Families tests + engine selftest on both OS |
| 17 | SparseDiff incremental re-verification | S3 | ScaleStudy tests on both OS |
| 18 | Adversarial verifier suite | S3 | Engine tests on both OS |
| 19 | Shadow simulation | S2 | run on Linux only; no CI job |

Research completion = (16 × 1 + 3 × 2/3) / 19 = **94.7 %** (report 06: 82.1 % over 13 components). The rise
comes from new components whose tests run on both platforms and from SCIP/VIPR being proven on Windows; it is a
stage measure of our research, not of product quality.

## 3. Production integration readiness
Correction of report 06: its "production engine 49.2 %" measured stage progress *towards* S5 and therefore counted
research stages. Strictly integrated components (S4+, merged and governed in production): **0 of 19 = 0 %** —
unchanged, by decision (integration postponed, PR #243 unreviewed, R07 blocking S02/S03). Research work does not raise
this number.
