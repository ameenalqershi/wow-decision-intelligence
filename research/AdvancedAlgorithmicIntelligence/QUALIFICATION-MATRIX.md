# التأهيل
| القدرة | الحالة | الدليل | المانع |
|---|---|---|---|
| baseline GeneralMath | Implemented، targeted replay PASS | evidence/general-math-replay.log | لا تأهيل عام |
| AAI-R02-001 | Prototype؛ theorem مثبت للنطاق المحدد | 25k oracle assignments و12 targeted check لكل تشغيل، 3 تشغيلات Linux | فصل process/هوية/dual lift/تكامل UDIR/Windows/corpus مختلط |
| GCG/PaPILO/FLINT/SCIP/VIPR | Under Research | project-studies | source tracing غير كامل |
| 15 مرجعاً أخرى | Not Started | UPSTREAM-REFERENCES | المرحلة التالية |
| CLST | Independently rechecked (existing scoped checker; not new qualification) | fresh 100k/1M; saved 10M | fresh 10M solve, external model parser |
Netlib/MIPLIB: Not Started (fresh external replay). لا Production Ready أو Benchmark Qualified جديد. لا دمج أو إغلاق القضايا.

| القدرة الإضافية | الحالة | الدليل | المانع |
|---|---|---|---|
| AAI-R02-002 | Implemented (research prototype), theorem proved | 3×54k sampled checks, 17 targeted per run, separate process accepts valid/rejects 6 tampered cases | UDIR integration, real corpus, external reviewer, Windows, runtime governance, solver A/B |

CLST synthetic scoped baseline: fresh 100k/1M/10M + separate verification PASS. Existing proof profile only; not broad Benchmark Qualified or new algorithm superiority. Netlib/MIPLIB, mixed external parser and industrial generality remain open.

| القدرة | الحالة | الدليل | المانع |
|---|---|---|---|
| AAI-R02-003 | Implemented research prototype; theorem scoped | 3×10000 oracle checks؛ 8577 exact per run؛ 19 targeted؛ sparse 100k square | exact upper for algebraic dependencies، source identity، independent process، sparse fill stress، external A/B، UDIR integration، Windows |

| القدرة | الحالة | الدليل | المانع |
|---|---|---|---|
| AAI-R02-004 | Implemented research prototype; scoped theorem | 3×337500 sampled mixed checks، 3×1500 independent Farkas checks، 24 targeted/تشغيل، separate process 2 accepted/6 rejected | Bareiss, real corpus, fill stress, external review, UDIR identity/authority, Windows, A/B |

| القدرة | الحالة | الدليل | المانع |
|---|---|---|---|
| AAI-R02-005 | Implemented research prototype; scoped theorem | 4×2200 exact rank oracle، 4×837 Farkas، 15 targeted/run، paired A/B + external-to-producer verifier | block 128 cap، real corpus، FLINT A/B، UDIR identity، fallback dispatch، production resource governance، Windows |

| القدرة | الحالة | الدليل | المانع |
|---|---|---|---|
| AAI-R04-001 | Implemented research prototype; scoped theorem | 3×3000 bound oracle checks, 25 targeted/run, separate proof replay 90k binary vars, 6 rejected cases | finite integer tiny blocks only, partition heuristic, no linking columns, multiplier optimization/repair, real corpus/GCG A/B, UDIR production |

| القدرة | الحالة | الدليل | المانع |
|---|---|---|---|
| AAI-R04-002 | Implemented research prototype; scoped theorem | 3×1000 exact oracle models; 705 improved bounds, 339 optimal, 1000 feasible per run; 16 targeted/run; independent full replay 60k vars | one master, finite tiny blocks, heuristic repair, no persistence/UDIR, real corpus and external A/B |

| القدرة | الحالة | الدليل | المانع |
|---|---|---|---|
| AAI-R04-003 | Implemented research prototype; scoped theorem | 3×1000 oracle checks, 873 stronger, 257 exact, 1000 feasible per run; 18 targeted; full separate replay 40k vars | 2–8 row borders, heuristic coordinate/repair, finite integer tiny blocks, linking columns/persistent memory/external real corpus/production pending |
