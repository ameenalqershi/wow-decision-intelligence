# Standalone engine readiness (phase 7, 2026-12-02; phase-6 matrix kept below for comparison)

Production integration remains **deliberately postponed** (owner's decision). Definitions and weights of the 18
phase-6 criteria are unchanged; criteria found missing in phase 7 are reported in a separate matrix so the two
percentages are never mixed. Met = 1, Partial = 0.5, Not met = 0; "Met" requires a reproducible test or evidence file.

## 1a. The 18 phase-6 criteria, re-assessed in phase 7

| # | Criterion | Phase 6 | Phase 7 | Evidence (phase 7) | Remaining gap |
|---|---|---|---|---|---|
| 1 | Sound data intake | Partial | **Met** | data manifest for all 7 families: source, version, unit, kind, rows, recordedAt, validUntil; 15 rejection classes × 7 families (`ManifestTests`) | — |
| 2 | Correct model building | Met | Met | unchanged + FJSP model checked against exhaustive search | — |
| 3 | Strong algorithms | Met | Met | + FJSP CP-SAT (circuit + warm start), Brandimarte bench | — |
| 4 | Target families supported | Partial | Partial | + flexible job shop, multi-objective (weights, limits, Pareto) | multi-site, multi-warehouse, maintenance planning, uncertainty still missing |
| 5 | Adaptive selection | Partial | Partial | + evidence escalation (fresh worker, larger budget) | learned layer still without proven gain |
| 6 | Independent verification of every decision | Met | Met | + supervisor re-verifies every plan a worker sends | — |
| 7 | Rejection of wrong/forged results | Met | Met | + forged objective/bound/plan, wrong id, garbage envelope, corrupted journal | — |
| 8 | Sound certificates | Met | Met | unchanged | mutation < 90 % on certificate code |
| 9 | Large models | Met | Met | unchanged | — |
| 10 | Stability under data change | Met | Met | + exact pool-mapped parallel diff (1,500 cases = naive) | — |
| 11 | Replanning | Met | Met | + FJSP machine-failure repair with frozen past | — |
| 12 | Resource management | Partial | **Met** | every request in a worker process: wall, CPU, memory (Linux RSS tree + GC limit; Windows Job Object), disk quota, max workers; tested through the engine on Linux and Windows (CI) | Linux memory is enforced by polling (cgroup not used) |
| 13 | Safe failure handling | Partial | **Met** | 17 injected faults, SIGSTOP, real cancellation in build and solve, supervisor restart; fallback worker | — |
| 14 | No result loss | Partial | **Met** | incumbent journal in every handler, recovery after crash/kill/cancel/restart, re-verified | bound certificates are not journaled (recovered plans carry no bound) |
| 15 | Reproducibility | Met | Met | + per-request recursive SHA-256 manifest, decision-plan.json | — |
| 16 | Target platforms | Met | Met | CI `ac97390`: Engine 62, Families 42, ScaleStudy 32, selftest 22, stress 40 on Linux AND Windows | — |
| 17 | Integration interfaces ready | Partial | Partial | test contracts + manifest | no adapter to Solver.Contracts (by decision) |
| 18 | Industrial simulation success | Partial | Partial | 3 seeds × 52 weeks × 13 policies, equal terminal conditions: 4-week window + change penalties beats the rule at 4 weeks (+8.4 % continuation, +11.9 % accrual) and at 52 weeks (+37.3 %), 0 unverified plans (`evidence/horizon-p7-summary.md`) | plans still ~3× more changeable than the rule (0.16 vs 0.05); 1 week below the cash reserve with the 4-week window; one synthetic plant only |

**Standalone-engine completion, phase-6 criteria: (14 × 1 + 4 × 0.5) / 18 = 16 / 18 = 88.9 %** (phase 6: 77.8 %).

## 1b. Criteria found missing in phase 7 (separate matrix)

| # | Criterion | Status | Evidence | Gap |
|---|---|---|---|---|
| N1 | Liquidity / financial-risk limits respected by plans | Partial | cash rows in the plant model, liquidity policies keep cash ≥ reserve in the study | research harness only, not in the engine's factory handler; profit cost measured |
| N2 | Plan stability control (nervousness) | Met | change penalties cut nervousness 0.38→0.14 (12-week) and 0.40→0.16 (4-week); gap-guarded freeze fixes the hard-freeze cascade (−9.0 % → +20.9 %) | not yet in the engine's factory handler |
| N3 | Management-defined multi-objective decisions | Partial | FJSP: weights/limits from the request, Pareto front = exhaustive | other families single-objective |
| N4 | Engine isolation stress on both OS | Met | `stress` in CI on Linux and Windows, 0 violations | — |
| N5 | Mutation score ≥ 90 % on decision-critical code | Not met | journal + manifest 63.8 % → 79.9 % (`evidence/mutation-p7.json`) | supervisor not measured; phase-6 components below 90 % |

**New criteria (separate): (2 × 1 + 2 × 0.5 + 0) / 5 = 60 %.** Combined view (23 criteria) is not used as the headline to keep the old figure comparable.

Reaching 100 % of these criteria would not exclude future errors and is not production readiness or proof of value
in a real plant.

## 1c. Phase-6 matrix (as published in report 07)


Production integration is **deliberately postponed** (owner's decision): nothing here is connected to the production
system or merged into `main`. Three measures are kept strictly separate.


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
