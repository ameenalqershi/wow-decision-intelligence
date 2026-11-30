# AAI-R02-005 — initial paired internal A/B
.NET 10.0.115 Linux shared host, seed 20261205; 2200 small exact rational matrices with known consistent RHS and independent dense rational rank oracle, 837 altered-RHS cases with independent ExactLinear.Infeasible Farkas oracle, 15 targeted checks per final run. Four final runs PASS, two rational-first and two Bareiss-first, warmup on small fixture. run1 exploratory excluded from medians.
Both producers operate on same model, both validate generated plan, equal reduction count required. Dense tests constructed diagonally dominant square coefficients + one dependent row; sparse blocks constructed independently. No external FLINT executable, no production MILP solve, no real corpus. Medians from four runs:
|profile|rows|cols|nnz|removed|Bareiss ms|rational ms|ratio old/new approx|
|---|---:|---:|---:|---:|---:|---:|---:|
|blocks100|300|300|700|100|1.215|1.445|1.19|
|blocks1000|3000|3000|7000|1000|80.38|88.295|1.10|
|blocks10000|30000|30000|70000|10000|165.445|253.835|1.53|
|blocks30000|90000|90000|210000|30000|351.17|446.47|1.27|
|dense12|13|12|149|1|0.475|2.545|5.36|
|dense24|25|24|579|1|4.44|27.425|6.18|
|dense48|49|48|2220|1|60.995|407.51|6.68|
|dense80|81|80|6125|1|351.855|2980.715|8.47|
Raw logs and computed medians.json authoritative. Some individual sparse runs slower than rational; no universal speedup. Whole process peak RSS 177704–191092 KiB includes both implementations and oracles; cannot attribute RSS to Bareiss alone. Dense80: 260952 exact divisions، 799 bits stored, 1577 intermediate; small blocks: 2 bits both. No old rational bit instrumentation. Separate existing EqualitySpanVerifier accepted original Bareiss certificate, rejected tampered weight. Earlier equality-span-verifier binary from same sources; no independent external reviewer.
