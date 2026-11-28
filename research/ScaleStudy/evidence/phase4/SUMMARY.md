# Phase 4 evidence — solving at scale, exact verification, exact MIP proofs

Research code only (no shared contract changed). Shared server: 2 cores, 7.6 GB, other projects running;
heavy runs in `systemd-run` units with `MemoryMax` and `nice`. Times are NOT production performance.

Tool versions: .NET 10, HiGHS 1.16.0 (NuGet native), SoPlex 8.1.0 exact, SCIP 10.1.0 (EXACTSOLVE, SoPlex 8.1,
GitHash c8e5737), VIPR (viprcomp/viprchk built against SoPlex 8.1). Licences: SCIP, SoPlex, PaPILO Apache-2.0; VIPR MIT.

## 1. Solving large problems: Lagrangian decomposition (`lagrange.jsonl`)
Capacitated multi-item lot sizing (CLST), generator seed 42, 2 resources, 20 periods, 200 subgradient iterations.
Capacity rows dualised; per-product Wagner–Whitin DP solved exactly in Int64; multipliers rounded to 1/2^16;
the lower bound is certified by shortest-path potentials re-checked by an independent checker; the plan is
repaired to capacity-feasibility and exactly verified by `SparseVerifier`.

| nonzeros | columns | rows | UB (verified) | certified LB | gap | wall s (n) | max RSS MB |
|---:|---:|---:|---:|---:|---:|---|---:|
| 99,345 | 33,300 | 22,240 | 738,040 | 738,009 | 0.0042% | mean 1.58, med 1.57, max 1.70, var 0.01 (3) | 59 |
| 497,083 | 166,620 | 111,120 | 3,729,804 | 3,729,795 | 0.0002% | mean 5.93, med 6.17, max 6.52, var 0.36 (3) | 92 |
| 994,345 | 333,300 | 222,240 | 7,465,915 | 7,465,897 | 0.0002% | mean 9.63, med 10.02, max 11.21, var 2.16 (3) | 125 |
| 2,983,214 | 999,960 | 666,680 | 22,426,762 | 22,426,707 | 0.0002% | 22.87 (1) | 199 |
| 4,972,083 | 1,666,620 | 1,111,120 | 37,387,042 | 37,356,771 | 0.081% | 55.86 (1) | 343 |
| 9,944,345 | 3,333,300 | 2,222,240 | 74,723,551 | 74,718,826 | 0.0063% | 86.05 (1) | 635 |

All runs: certificates valid, plan exactly feasible, verified objective == reported, bound <= verified.
Saving vs lot-for-lot ~20%. Reference: HiGHS on the 1e5 instance, 60 s: 740,758 (worse than 738,040 in 1.6 s).
Not optimality proofs (gap > 0). Problem-specific strategy, not a general MIP method.

## 2. Industrial simulation: integrated vs sequential departments (`plant.jsonl`)
30 products, ~10.8k nonzeros; procurement (lead time, supplier capacity), raw stock via BOM, production with setups,
machine hours with overtime, finished goods, lost sales, truck capacity. 4 scenarios x 3 seeds; HiGHS 60 s with native
interrupt (stopped at 60.04–60.17 s). Both plans exactly verified on the same model.
- Total cost saving: mean 10.5%, median 10.3%, min 6.7%, max 17.4%, variance 0.00085. Largest under machine breakdown (13.8% mean).
- Service level: sequential 52–68% → integrated 60–75% (better in 12/12).
- Certified optimality gap of the integrated plan (own independently checked bound): 4.5–7.8%.
- Department costs: lost sales lower 12/12 (−9% to −33%), inventory lower 12/12, production lower 11/12,
  procurement higher 6/12 (up to +10.3%), distribution higher 12/12 (+6.8% to +21.9%) because more demand is served.
  A strict "no department worse" requirement would need explicit per-department budget constraints.
Simulation on generated data, not a factory trial. The baseline is a simplified sequential plan.

## 3. Exact LP proofs (`exactlp.jsonl`) and exact repair of mixed incumbents (`repair.jsonl`)
- 9/9 Netlib LPs proven optimal exactly (SoPlex exact primal + independent box-Lagrangian bound equality), 0.04–5.3 s, <= 85 MB.
  80bau3b exact optimum 987224.1924090902 and greenbea −72555248.12984599 differ from the published references (known errata).
- 17/19 MIPLIB incumbents exactly feasible after fixing integers and re-solving the continuous part exactly;
  ran14x18-disj-8 rejected (exact LP infeasible with HiGHS's integers); p2m2 infeasible as expected.

## 4. SCIP exact + VIPR (`vipr.jsonl`), 240 s, 1500 MB SCIP limit
Chain: SCIP exact writes a certificate → `viprcomp` → `viprchk` → `ViprCrossCheck` (certificate problem ⊆ our exact model,
same variables/integrality/sense/objective) → certificate solutions re-verified exactly on our model → bound == objective.
- PROVEN OPTIMAL 5/19: flugpl 1201500 (0.17 s), egout 5681007/10000 (0.3 s), gr4x6 4047/20 (0.08 s),
  dcmulti 188182 (6.7 s; certificate 26→47 MB; check 3.6 s), bell5 28020020286/3125 (18.2 s; 121→123 MB; check 7.7 s).
- Time limit 11/19 (gesa2 1.09%, gen-ip054 1.17%, gen-ip002 1.51%, mas76 3.62%, ...). Certificates of unsolved runs reach 3 GB.
- SCIP internal error −15 with certificate enabled 3/19 (neos5, qiu, neos-3046615-murg); does not occur without the certificate.
- Findings: SCIP exact reads MPS decimals through binary floating point (bell5: 0.000833 →
  6146455125360022893/7378697629483820646400), so the certificate proved a different problem — rejected by the
  cross-check; SCIP now reads our model written with rational tokens. A redundant restated `LO 0` bound makes SCIP
  emit `+infinity` split coefficients rejected by viprcomp; avoided. Tampered rhs/coefficient/row/objective/sense/solution:
  all rejected.
- Comparison: HiGHS (tolerance-based, no proof) reports optimal on gesa2 in 1.39 s, bell5 1.29 s, dcmulti 6.55 s.
  SCIP exact + VIPR is a proof layer for small/medium models, not a production solving engine.

## 5. Time limits and forced kill (`hardkill` mode)
Root cause of HiGHS overruns: root-node cut separation (0.5 s → 32.6 s on 1e4 lot sizing, 2,510 cuts) runs without any
callback or time check. Fix: every improving incumbent (callback type 4) is journaled atomically (tmp + rename);
the solver runs in a child process killed with its process tree at limit + grace; the parent recovers the last incumbent
and verifies it exactly. Result (10 s + 3 s): parent wall 13.2 s, 0 orphans, recovered incumbent exactly feasible (86646),
with and without the native interrupt.
