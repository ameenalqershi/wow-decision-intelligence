# Phase 5 — coordination with the team's work (2026-12-01)

## Sync
- `algorithm-1` merged `main` at `58d53a9` (85 team commits, PRs #276–#290) without conflicts; nothing was pushed
  to `main` and no team branch was modified.
- Not merged into `algorithm-1`: `research/uadie-advanced-algorithmic-intelligence` (AAI, #283, "not merged without
  owner approval") and `work/266-runtime-qualification` (#291, open PR). Merging them here would carry them into
  `main` through PR #243 without their owners' approval; they are used as read-only references.

## What the team already has (do not duplicate)
| Area | Team component | Our position |
|---|---|---|
| UADIE production path (opt-in SolverPlanner route, workers via WorkerGovernor, EvidenceClassifier) | `src/Uadie.*`, #276 | Consume; no parallel production path from `algorithm-1`. |
| Exact affine column elimination, linking decomposition, incremental re-optimisation | `research/Industrial*` (#277, gates 15–16) | Not re-implemented. Our Lagrangian/VIPR results are referenced by their panel (reference `b1b4ec5`). |
| Certified presolve: proportional rows, dominance, equality span, Bareiss rank, block-angular bounds | AAI branch (#283) | Candidate reuse once qualified/merged by its owner; not copied. |
| Frozen industrial holdout campaign, cancellation boundaries | R23 (#266, #284–#290) | Our CP-SAT/HiGHS deadline and kill measurements complement it (worker level vs. engine level). |

## What phase 5 adds that the team does not have
Problem families beyond affine MIP/CLST (Taillard flow shop, Solomon VRPTW) with specialised strategies, exact
verifiers and valid bounds; equal-budget engine comparisons; adaptive selection with held-out evaluation; HiGHS
without reflection; bounded/streamed VIPR certificates; CP-SAT deadline and hard-kill measurements.

## Blocked dependencies (not bypassed)
| Task | Issue | State | Blocked by |
|---|---|---|---|
| R07 native adapters & redistribution | #7 | open, `status:blocked`, owner | — |
| S02 integer scheduling adapter | #27 | backlog | M08, S01, **R07** |
| S03 LP/MILP adapter | #28 | backlog | M08, S01, **R07** |
| S07 worker governance | #32 | **closed** | — |
| S08 budgeted portfolio (ours) | #33 | active, PR #243 open, no review yet | — |
| S09 hints & solver switching | #34 | backlog | **S08**, S04 |
| X09 learned vs deterministic selection | #46 | backlog, unassigned | S06 (closed), **X07 #44** ← **F03 #11** (open, owner) |
| X12/X13 registration | via EP04 #182 | requested 2026-11-28, no answer | — |

Consequence: the selector (`Families/Selector.cs`) stays research under S08's scope ("smart selection" of the
portfolio). It is ready to be handed to X09 when X07/F03 close; X09 cannot be claimed today (`tools/claim.sh`
refuses blocked issues and we do not bypass it).
