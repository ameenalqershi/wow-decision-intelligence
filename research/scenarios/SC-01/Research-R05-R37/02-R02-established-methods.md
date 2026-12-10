# SC-01 / R02 — Established methods baseline

Status: executed research; team review pending. No production changes.
R01 source: [mathematical study](../01-R01-mathematical-study.md).
All 46 synthetic cases are recorded in cases.json. One fixed machine, nonpreemptive mandatory operations, integer ticks, monotone supply, consumption at start, weighted tardiness; one outage regression only. L0 has no material requirement, L1 adds one material. Arrivals at t are available to starts at t.

## Mathematical formulation
C_i=s_i+p_i; T_i=max(0,C_i-d_i); minimize Z=sum_i w_i T_i.
0<=s_i<=H-p_i. Occupancy [s_i,C_i) is disjoint. For every t, sum_{i:s_i<=t} q_i <= initial + sum_{r<=t} receipt_r.
Manual anchor: A(p=3,d=4,w=3,q=1), B(p=2,d=2,w=1,q=1), initial=1, receipt (3,1), H=10. A then B starts (0,3), Z=3. B then A starts (3,0), Z=6. Earliest feasible schedule for each order dominates later starts under nonnegative weights; therefore min(3,6)=3 is an independent proof. With outage [1,3), earliest A then B costs 12, reverse costs 15, so optimum 12.
MILP: x_{i,t} binary start indicator for feasible t. sum_t x_{i,t}=1; sum_i sum_{s:s<=t<s+p_i} x_{i,s}<=1; sum_i q_i sum_{s<=t} x_{i,s}<=A(t). Objective sum_{i,t} w_i max(0,t+p_i-d_i)x_{i,t}. Exclude outage-overlapping columns. CP-SAT: integer starts, fixed intervals, NoOverlap, reservoir at receipt/start events with net simultaneous changes, exact max tardiness. Both encode the same discrete model.
FIFO input order; SPT increasing p; EDD increasing d; WSPT increasing p/w (zero weight last); ATC chooses max (w/p)*exp(-max(0,d-p-t)/(2*mean remaining p)). Priority methods choose next job before waiting for its material; this can induce idle. WSPT is exact for weighted completion time absent additional constraints, not weighted tardiness in general.

## Executed baseline
OR-Tools 9.15.6755 CP-SAT; OR-Tools linear solver adapters SCIP 10.0.0 (SoPlex 8.0.0), CBC 2.10.12, HiGHS 1.12.0 (version from native solve log; wrapper misleadingly reported PDLP Solver). Requested one thread and 2000 ms each, CP-SAT seed 1; serial on VPS. Timings measure Solve only, single repetition, not model build or robust performance rankings. All 172 returned engine schedules independently checked tick by tick for capacity, material and objective. All 43 feasible objectives agree; 3 infeasibility statuses agree. Solver optimality is numerical/solver-reported, not an exported formal certificate.

| Solver | Optimal | Feasible only | Infeasible | median solve ms | max solve ms |
|---|---:|---:|---:|---:|---:|
| CP-SAT |42|1|3|6.11|2000.39|
| SCIP |43|0|3|15.94|304.343|
| CBC |43|0|3|22.14|261.381|
| HiGHS |43|0|3|24.78|648.611|

L1-n14-s17: CP-SAT incumbent 337, best bound 101, relative gap (337-101)/337=70.03%; SCIP/CBC/HiGHS all report optimum 337. Distinguish a matching feasible value from a solver proof. No global speed ranking implied.

| Rule | matches optimum /43 | aggregate objective |
|---|---:|---:|
| FIFO |6|10396|
| SPT |7|7560|
| EDD |15|4755|
| WSPT |11|5225|
| ATC |15|2805|
| Reference |43|2349|

All five rules returned feasible schedules for all 43 feasible cases. ATC aggregate excess (2805-2349)/2349=19.41%. Aggregate weights are synthetic units, not monetary savings; sample sizes are not general performance guarantees. Detailed results and starts in multi-results.csv and multi-plans.json.
Intentional-idle counterexample: A=(4,20,1,1), B=(1,2,10,2), initial 1, receipt (1,2). FIFO yields Z=30; idle until tick 1 then B then A yields Z=0. Stock-short, late receipt and horizon-short cases infeasible in all four engines.

## Mathematical improvement candidate (not yet implemented/tested)
For a partial permutation S with end t, cumulative consumption Q(S), incurred z, earliest material-ready time R(u), a valid relaxation lower bound is
LB=z+sum_{i not in S} w_i max(0,max(t,R(Q(S)+q_i))+p_i-d_i).
Proof: every remaining operation starts no earlier than t and cannot consume before its required cumulative quantity is available; ignoring competition for the machine only relaxes constraints. Nonnegative weights preserve the bound. If R is infinity for any required quantity, the node is infeasible. Combining with any other valid lower bound via max preserves validity. ATC can seed a feasible upper bound. Branch-and-bound prune if LB>=UB (when seeking one optimum). This is a standard bound construction, not a novelty claim. Next: manual derivation of stronger capacity bound and compare R01 exact DP, branch-and-bound and CP-SAT with severe material delays, repeated timing, more jobs. Do not advance to L2 until L1 review.

## Reproduce
In a dedicated Python research venv, install ortools==9.15.6755 and run python multi_solver.py. Bundled solver availability is platform-dependent. This is an experimental harness only, not product code. No commercial solver license available in this experiment; Gurobi, CPLEX, MOSEK not run. No ERP data or production claims.
