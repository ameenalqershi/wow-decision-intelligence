# R23 campaign 2: six further restricted families
Baseline engine 996841b75a9aec28c10aae8bd6393824c0a0b2f0. New seed ranges 21100–21600 (one per family), 92100–92601 (two per family). No engine tuning. Freeze generator, oracle, run script and sources before calibration. Same host Release assembly identity as campaign 1.
- LP: independent three-row continuous purchasing models, analytic endpoint optimum.
- Mixed MIP: integer packs, continuous single units, exhaustive pack counts; no claim on arbitrary mixed matrices.
- Components: 130 independent mixed purchasing rows (260 activities), sum of individually enumerated optima.
- Scheduling: three disjoint two-job chains with random releases/due dates/costs, exhaustive start pairs; lexicographic tardiness then cash.
- Uncertainty: parameterized two-scenario common-first-stage decisions, enumerate four shared masks with exact expected cash; fixed scheduling topology permits all masks; no claim on arbitrary multistage or CVaR.
- Memory: 12 binary purchasing groups and one shared capacity; enumerate all 4096 choices, compare revised cold solve and restored checkpoint, verify both. Capture uses ten unchanged suffix groups. Require reuse of ten groups plus exact certification. Checkpoint is a solver candidate, not a trusted verifier authority.
Required 100% per family, exact independently verified objective=bound=oracle, all stages successful, source proof hashes matched. 10s solver where exposed, 30s external process per stage. Preserve all failures/timeouts. This is unblinded engineering holdout; independent human custody/review and general benchmarks remain outstanding. No code changes to engine.
