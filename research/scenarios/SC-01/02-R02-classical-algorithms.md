# SC-01 / 02-R02 — Classical algorithms baseline
Status: executed research baseline, not production qualification. Reuses the 46 synthetic L0/L1 cases of R01; no model expansion. All mandatory, one fixed machine, integer ticks, monotone material receipts, non-preemptive, weighted tardiness, finite horizon. One outage smoke case.
## Known algorithms first
FIFO: input order (proxy for arrival order, no arrival timestamps); SPT: ascending p; EDD: ascending d; WSPT: ascending p/w, zero weight last; ATC: descending (w/p)*exp(-max(0,d-p-t)/(2*mean_remaining_p)), k=2, re-evaluated after each selection. All use earliest feasible start for selected operation, respecting stock and downtime. These are adapted dispatch baselines, not claims that classical rules are optimal for weighted tardiness. 
Independent exhaustive permutation enumeration, n<=8: earliest feasible schedule per order, exact under the monotone supply and nonnegative-weight assumptions (see R01 proof). Time-indexed binary MILP: x_i,t=1 if operation i starts at tick t; sum_t x_i,t=1; sum_i sum_{s:s<=t<s+p_i}x_i,s<=1; sum_i q_i sum_{s<=t}x_i,s<=A(t); minimize sum_i,t w_i max(0,t+p_i-d_i)x_i,t. Outage-overlapping starts excluded.
## Executed results
SciPy 1.17.0 milp (HiGHS backend), 5s limit per solve, requested relative gap zero. 46/46 cases completed: 43 solver-reported optimal, 3 infeasible. All 43 integer schedules independently tick-verified; 28 cases cross-checked by permutation enumeration (25 optimal + 3 infeasible). All 46 agree with recorded R01 DP results, including 12 newly cross-checked n=12/14 cases. Maximum observed absolute difference between objective and reported lower bound 4.27e-14 (floating point); not a formal exact-arithmetic certificate.
| Method | Feasible on 43 | Matched optimum | Sum of weighted ticks |
|---|---:|---:|---:|
| FIFO |43|6|10396|
| SPT |43|7|7560|
| EDD |43|15|4755|
| WSPT |43|11|5225|
| ATC |43|15|2805|
| HiGHS MILP |43|43|2349|
Sum is descriptive of these cases, not money nor a population performance estimate.
| Case | FIFO | SPT | EDD | WSPT | ATC | MILP |
|---|---:|---:|---:|---:|---:|---:|
| L1 anchor |3|6|6|3|3|3|
| L1 outage |12|15|15|12|12|12|
| L1 idle benefit |30|0|0|0|0|0|
| L1 n8 seed29 |62|89|43|47|9|8|
| L1 n10 seed17 |442|456|239|223|121|109|
| L1 n14 seed17 |1090|753|761|576|400|337|
ATC has lowest aggregate cost among these heuristics, but 28/43 are suboptimal; total cost 19.4% above solver optimum. No general superiority claim. 
## External baselines pending
OR-Tools CP-SAT, SCIP, CBC, Gurobi, CPLEX/CP Optimizer and MOSEK not executed in R02; packages/executables unavailable in checked environments, commercial licenses unverified. Source references: https://developers.google.com/optimization/scheduling/job_shop ; https://highs.info/ ; https://scipopt.org/ ; https://www.ibm.com/products/ilog-cplex-optimization-studio/cplex-cp-optimizer ; https://docs.mosek.com/latest/capi/mip-optimizer.html . Existing C# ScheduleStudy is a two-job CP-SAT fixture, not an executed R02 comparison.
## Review / next
Use the same cases, constraints, objective, per-case budget, thread count, versions and feasibility validator for each external solver; record status, bounds, solve time, memory and gap. R02 does not control HiGHS thread count explicitly; timing is diagnostic only. FIFO is a proxy; ATC k=2 chosen provisionally. Expand deliberately supply-constrained data, then L2 multiple fixed machines. No new UADIE algorithm or production merge before review. Local evidence package contains benchmark.py, cases.json, results.csv and run.log. Python used only for independent research; C# remains product language.
