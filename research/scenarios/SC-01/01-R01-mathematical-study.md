# SC-01 / R01 — Single-machine production scheduling (L0–L1)

**Status:** research candidate; independent team review pending. No production engine changes.  
**Source:** [pilot specification](../../../docs/design/production.md) (main blob 2965aad2ea8d6a23589778b7143a2ca226347867), [ScheduleStudy](../../../research/ScheduleStudy/Program.cs) (main blob 4a318d59cd03d00c6e81fd37ad77d7a1070ff4f5), SC-01 supplied PDF, 2026-12-09.

## 1. Scope and assumptions
Mandatory non-preemptive operations, one machine, integer ticks, p_i>0, w_i>=0, q_i>=0, one material, nonnegative exogenous receipts, consumption at start; arrivals at t precede starts at t. All jobs available at zero. Hard horizon H. No setup, alternate machines, splitting, overtime or stability objective. The original outage [1,3) is a smoke test only. Weighted tardiness units are not currency.

## 2. Mathematical model
C_i=s_i+p_i; T_i=max(0,C_i-d_i); minimize Z=sum_i w_i T_i.
0<=s_i<=H-p_i; half-open occupancy [s_i,C_i) pairwise disjoint.
For each tick t, sum_{i:s_i<=t} q_i <= I0 + sum_{k:r_k<=t} Q_k = A(t).
Define R(u)=min{t:A(t)>=u}, infinity if absent; Q(S)=sum_{i in S}q_i.

## 3. Exact candidate: Pareto-label subset DP
State (S,t,z), initial (empty,0,0). For each i not in S:
- s=max(t,R(Q(S)+q_i)); if s+p_i>H, reject. For the outage smoke case, shift to earliest non-overlapping start.
- t'=s+p_i; z'=z+w_i max(0,t'-d_i); S'=S union {i}.
- Discard a label if another label for the identical S' has time <= t' and objective <= z'. Remove labels dominated by the new label. Preserve backpointers.
- At full S select minimum z; no full label implies infeasibility.

**Proof:** any nonpreemptive one-machine plan defines a permutation. In a fixed order, earliest feasible starts weakly improve each completion because supply is monotone and depends only on cumulative consumption of the prefix; nonnegative weights preserve monotonicity. Thus every feasible permutation has a weakly better earliest schedule. Equal subsets imply identical consumed quantity and remaining jobs, so any continuation feasible from a later label can be simulated from the earlier one with no greater objective. Induction on subset size proves completeness and optimality. Fixed, immutable outage intervals preserve monotonicity of earliest-fit. Intentional idle is possible by choosing a future-available next job. Dominance is not valid unchanged for sequence-dependent setup, multiple machine availability vectors or non-monotonic inventory.
L0 has one completion time per subset: O(n*2^n) transitions. L1 may have O(H) labels per subset, O(n*2^n*H^2) naive dominance work and O(2^n*H) label storage excluding paths. Exponential; use as small-instance oracle, not universal scalable solver.

## 4. Independent time-indexed MILP
Binary x_{i,t}=1 iff i starts at t; t=0..H-p_i (exclude outage-overlapping columns).
- sum_t x_{i,t}=1
- sum_i sum_{s:s<=t<s+p_i} x_{i,s}<=1
- sum_i q_i sum_{s<=t}x_{i,s}<=A(t)
- min sum_{i,s} w_i max(0,s+p_i-d_i)x_{i,s}.
Independent tick verifier recalculates occupancy, supply and objective from integer starts. MILP is a numerical cross-check, not a formal proof certificate. Brute force over all integer starts additionally cross-checked the 10 fixtures with <=2 jobs.

## 5. Executed experiment R01
46 instances, 43 feasible, 3 infeasible. 31 MILP optimal values matched, 3 infeasibilities matched, 12 larger cases (n=12/14) not run with MILP. All 43 returned schedules passed tick verification. EDD was optimal on 15/43, WSPT on 11/43. These are sample counts, not generalized accuracy estimates. Independent research harness: Python 3 / SciPy 1.17.0, HiGHS MILP; not a product implementation. Data and harness supplied in local R01 package. No C# implementation or original CP-SAT rerun in this round.

| Case | DP | EDD | WSPT | MILP |
|---|---:|---:|---:|---|
| L0 anchor |3|3|3|3|
| L1 anchor |3|6|3|3|
| outage smoke |12|15|12|12|
| L1 n4 seed17 |12|34|34|12|
| L1 n4 seed43 |37|94|55|37|
| L1 n8 seed29 |8|43|47|8|
| L1 n10 seed17 |109|239|223|109|
| L1 n12 seed29 |236|481|297|not run|
| L1 n14 seed17 |337|761|576|not run|

Synthetic pairs: n=4,6,8,10,12,14, seeds 17,29,43; Python random.Random(seed*100+n); for each job draw p in [1,5], d in [2,3n], w in [1,9], q in [1,3] in that order. H=sum p+10. L0 q=0. L1 total Q, initial floor(Q/3), receipt at 3 floor(Q/3), receipt at 8 remaining. 36 paired cases plus 10 fixtures. Receipts were usually not binding at larger sizes: deliberately severe supply scenarios remain needed. MILP time limit 3s per instance, zero requested relative gap, only n<=10.

## 6. Attempts to break model
- Anchor A=(p3,d4,w3,q1), B=(p2,d2,w1,q1), initial=1, receipt=(3,1), H=10: A[0,3), B[3,5), Z=3; reverse earliest order Z=6.
- Same with outage [1,3): A[3,6), B[6,8), Z=12.
- Insufficient stock: two jobs q=2 each, stock=1, receipt=(3,2), H=10: infeasible.
- Supply at H cannot support positive-duration operation ending by H: p=2, H=5, receipt=(5,1), initial=0: infeasible.
- Horizon shorter than total duration: p=4,4, H=7: infeasible.
- Intentional idle: A=(4,20,1,1), B=(1,2,10,2), initial=1, receipt=(1,2), H=12; idle [0,1), B[1,2), A[2,6), Z=0; forcing available A first gives Z=30.
- Zero weights, exact receipt/start equality, and two receipts at the same tick were tested.
- Total-material-only checks and greedy work-conserving schedules are unsafe. When multiple operations share a job due date, operation-level and job-completion objectives differ; do not silently reinterpret.
- Input validation, overflow, irregular calendars, source UOM, missing ERP fields and real production data are not qualified.

## 7. Review gates / next round
L2 fixed multiple machines, L3 release/precedence, L4 multiple materials/UOM, L5 calendars, L6 alternative machines, L7 sequence-dependent setup, L8 splitting, L9 hard deadlines, L10 overtime, L11 stability. Before L2: team reproduces R01, challenges dominance proof, expands adversarial inventory patterns and n=12/14 independent checks; freeze accepted assumptions. Compare CP-SAT, time-indexed MILP, exact DP and scalable bounds without conflating proof, feasible solutions and solver-reported optimality. No merge or ERP writeback before approval.
