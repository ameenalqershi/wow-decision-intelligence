# Research → production plan and readiness matrix (phase 5)

## Stages (each component is at exactly one stage; a stage counts only when its evidence exists)
| Stage | Meaning | Evidence required |
|---|---|---|
| S1 Prototype | code runs on examples | commit |
| S2 Verified research | independent verifier / brute-force or proof tests, reproducible runs | tests + evidence files |
| S3 Cross-platform research | the same tests pass on Linux **and** Windows CI | CI run |
| S4 Integrated | behind an agreed shared contract (registered task, review) | merged PR into `main` |
| S5 Production-qualified | governed workers, limits, failure/kill tests, audit trail, ops docs | qualification record |
| S6 Field-validated | a real plant trial with measured value | trial report |

Percentages: research = mean over components of min(stage,3)/3; production engine = mean of min(stage,5)/5;
real-plant readiness = mean of stage/6. Every component has weight 1 (no hand-picked weights).

## Target pipeline and where each piece sits
`data intake → validation → model → engine/strategy selection → solve → independent verification → evidence class
→ store results/certificates → human review & approval`

| Pipeline step | Owner component (team, `main`) | Our contribution (research, `algorithm-1`) |
|---|---|---|
| Intake, validation | Manufacturing.Data, ModelImport, Uadie.Factory.Adapter | — |
| Model | UDIR (reference), DML, Uadie.Industrial | exact sparse model + codec (X12, registration requested #182) |
| Selection | Solver.Planning | portfolio S08 (PR #243), selector (X09 blocked by X07 ← F03) |
| Solve | adapters S02/S03 (blocked by R07) | HiGHS C-API binding + interrupt + journal + hard kill; CP-SAT deadline/kill; specialised strategies |
| Verify | Verification.Independent / Bounds | exact sparse verifier, safe bounds (X13), SoPlex exact LP, SCIP-exact+VIPR+model cross-check |
| Evidence class | Verification.Evidence, EvidenceClassifier | 7-class taxonomy (research), never overriding the production classifier |
| Store | Enterprise.Persistence, Evidence | compressed proven certificates (keep ≤ 64 MB) |
| Review | Studio / human approval (existing architecture) | no bypass; research outputs are proposals |

## Readiness matrix (2026-12-01)
| # | Component | Stage | Evidence | Remaining to next stage |
|---|---|---|---|---|
| 1 | Exact sparse model + codec | S3 | ScaleStudy tests, research CI Linux+Windows | X12 registration/contract review (#182) |
| 2 | Independent exact verifier | S3 | 28 tests + differential/mutation tests, CI | same as 1; mutation score target |
| 3 | Safe bound certificates | S3 | brute-force bound tests, CI | same; tightness loss on some models (plant multi-breakdown) |
| 4 | Exact LP proof (SoPlex oracle) | S2 | 9/9 Netlib proven | Windows build of SoPlex; packaging; R07 redistribution review |
| 5 | SCIP exact + VIPR + model cross-check | S2 | 5/19 MIPLIB proven, streamed certificates | Windows; packaging; SCIP crash reports to upstream (after coordination) |
| 6 | CLST Lagrangian (≤10M nonzeros) | S2 | phase 4 ladder; reproduced independently by the team (AAI, fresh 10M) | multi-seed stability (running), CI job, contract for decomposition route |
| 7 | HiGHS binding (no reflection) + interrupt + journal + kill | S2 | identical results on 4 MIPLIB; kill tests | move into the shared adapter after R07 (S03) |
| 8 | CP-SAT deadline / kill / journal | S2 | measurements running | adapter integration (S02 after R07) |
| 9 | Portfolio S08 | S3 | 39 tests, CI Ubuntu+Windows | review of PR #243 → S4 |
| 10 | Adaptive selector | S2 | held-out evaluation (running) | X09 claim when X07/F03 close |
| 11 | Flow shop family | S3 | Taillard, research CI Linux+Windows | contract for scheduling route (S02) |
| 12 | VRPTW family | S3 | Solomon, research CI | independent lower bound; routing contract |
| 13 | Plant simulation v2 + replanning | S2 | 11 scenarios × 3 seeds (running) | real data; stronger certified bounds; field trial |

Computed from the table: 13 components (6 at S3, 7 at S2). Research completion (cap S3) = (6 × 1 + 7 × 2/3)/13 = **82.1 %**; production engine (cap S5) = (6 × 3/5 + 7 × 2/5)/13 = **49.2 %** (none at S4 yet); real-plant readiness (cap S6) = (6 × 3/6 + 7 × 2/6)/13 = **41.0 %**.
These measure stage completion of our components only, not the whole WOW DI product, and say nothing about value in a plant.

## Production conversion plan (in dependency order)
1. **Unblocked now** (independent of shared contracts): keep research CI green on Linux+Windows; finish multi-seed
   stability; package SoPlex/SCIP/VIPR builds reproducibly for Windows (needed before any redistribution review).
2. **S08 review (PR #243)** → S4 for the portfolio. Separate PRs for research vs. S08 if the reviewer asks.
3. **R07 (#7)** unblocks S02/S03: then move the HiGHS C-API binding, interrupt, incumbent journal and process-tree
   kill into the shared adapter (not before; no unilateral shared-component change).
4. **X12/X13 registration (#182)** → propose the exact sparse model/verifier/safe bound as an *additional* evidence
   provider under the existing EvidenceClassifier (UDIR stays the reference).
5. **X07 → X09**: hand the selector and its held-out evaluation to X09.
6. Field preparation: real data mapping through the team's Factory adapter; human review stays mandatory.
