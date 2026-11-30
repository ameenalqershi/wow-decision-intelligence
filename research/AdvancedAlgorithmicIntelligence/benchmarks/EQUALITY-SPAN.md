# AAI-R02-004 — Linux measurements
Seed 20261204، .NET 10.0.115. 1500 نماذج mixed بثلاث متغيرات وثلاث معادلات (إحداها توليفة غير متناسبة من اثنتين)، 225 grid points لكل نموذج: 337500 sampled feasibility/objective comparisons، 1500 changed-RHS conflicts with independent ExactLinear.Infeasible Farkas check، 24 targeted checks per final run. Three final runs PASS (run2–4). run1 pre-composite proof.
|rows|vars|nnz|removed|median discovery ms|median verify ms|
|---:|---:|---:|---:|---:|---:|
|300|300|700|100|1.25|0.12|
|3000|3000|7000|1000|12.88|1.26|
|30000|30000|70000|10000|148.19|16.92|
|90000|90000|210000|30000|462.36|59.50|
Independent synthetic 3-row blocks, no dense/worst-case or industrial claim. RSS whole process 156896–159048 KiB. Separate process accepted equality reduction and composite exact rank=2, accepted changed-RHS genuine conflict as ProvenInfeasible, rejected six mutations (weight, missing terms, singular minor, hash, false conflict, changed source RHS with old hash). Shared arithmetic and model; independent of producer execution, not independent external reviewer. No runtime solve A/B.
