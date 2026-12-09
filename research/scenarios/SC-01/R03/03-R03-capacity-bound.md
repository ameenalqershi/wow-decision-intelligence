# SC-01 / R03 — Branch-and-Bound with capacity-aware lower bound

Status: executed research; team review pending. No production engine changes.
Baseline: [R02](../R02/02-R02-established-methods.md).
Scope: L0-L1, one fixed machine, integer ticks and nonnegative integer due dates/weights/consumption, positive integer processing durations, monotone exogenous receipts, consumption at start, immutable outage regression. Mandatory nonpreemptive operations; horizon H.

## Mathematical derivation
At a prefix S, end time t, cumulative consumption Q(S), accumulated objective z, remaining jobs U. Let A(v) be cumulative available material and R(q)=min{v:A(v)>=q}. Let e_i be earliest feasible completion from t ignoring competition, computed by earliest-fit after max(t,R(Q(S)+q_i)) through fixed outages. If impossible by H, the branch is infeasible.
LB1=z+sum_{i in U} w_i max(0,e_i-d_i).
For integer time, tardiness cost equals sum over ticks u=d_i,...,C_i-1 of w_i. At u, define D(u)=sum_{i in U:d_i<=u}w_i. Completed due jobs must be in E(u)={i in U:d_i<=u,e_i<=u} and their total duration cannot exceed K(u)=available machine ticks in [t,u), or zero if u<t. Relax binary completion indicators to 0<=x_i<=1:
F(u)=max sum_{i in E(u)}w_i*x_i subject to sum p_i*x_i<=K(u).
Solve by descending exact w_i/p_i, with at most one fractional item; floor(F(u)) computed by integer arithmetic. The true completed due weight is integer and <=floor(F(u)). Summing the per-tick inequalities gives LB2=z+sum_{u=0}^{H-1}(D(u)-floor(F(u))). Independent maximizations at each tick relax cross-tick consistency, hence cannot overstate cost. Because F(u)<=sum weights of E(u), the summand includes every individually unavoidable unit of tardiness; LB2>=LB1. No novel-algorithm claim. Do not round a floating-point bound without a verified safe direction. For noninteger weights use rational scaling or avoid floor; negative due dates require extending the summation domain.
Prune if LB>=feasible incumbent UB when seeking one optimum. Also reject if total remaining duration exceeds available capacity or total material is insufficient. For a fixed permutation, earliest feasible placement weakly improves all completions; monotone supply and nonnegative weights preserve this. Thus enumerating prefixes and pruning with valid bounds preserves optimum. Complexity remains exponential; per-node LB2 O(H*n) after density order, excluding earliest-fit and set operations. The implemented reference also sorts branch choices.

## Manual example
A=(p2,d2,w4), B=(2,2,3), C=(2,2,2), H=6, all available. LB1=0. At u=2,3,4,5, D=9 and floor(F)=4,5,7,8 respectively. LB2=5+4+2+1=12. Optimum 14: all jobs equal duration, arranging larger weight earlier minimizes tardiness by adjacent exchange; A,B,C gives 0+6+8=14.

## Executed experiment
46 R02 cases + 12 new severe supply cases (6/8/10/12 jobs, seeds 17/29/43; initial floor(Q/10), floor(Q/4) at tick 8, balance at tick 16; H=sum p+20). Reference: R02 HiGHS; new cases SCIP MILP, each returned optimal, schedule independently tick-verified. Identical ATC incumbent and child order across 3 DFS modes, no dominance caching in search; 100000 visited nodes or 0.8 s wall time per method/case, whichever comes first. 'zero' still uses feasibility pruning and accumulated objective; it is not pure exhaustive enumeration. Timings single serial VPS run, Python experimental harness only. Bound checks: 1263 reachable nonterminal states on n<=6 compared with exact suffix enumeration without these pruning bounds; suffix oracle shares earliest-fit calculation, so not fully independent. 165 returned schedules independently tick-verified (includes repeats across methods). 55 feasible and 3 infeasible.

| Method | Optimal | Infeasible | Limited | Median ms |
|---|---:|---:|---:|---:|
| zero suffix bound |33|3|22|54.229|
| individual LB1 |47|3|8|1.8285|
| capacity LB2 |55|3|0|6.083|

All completed outcomes match external reference. Root LB2 strictly improves LB1 in 43/58 cases (including infeasible cases in denominator); equal otherwise on finite roots. On 50 cases both LB1 and LB2 complete, nodes 342534 vs 44296 (87.07% reduction), sum solve time 2730.702 vs 1876.471 ms (31.28% lower). On 36 cases all three complete: nodes 283780/15248/6298, total 1152.377/87.25/168.079 ms. LB2 is slower than LB1 on this easier subset: prefer future adaptive selection, not universal speed claim. Max LB2 time 673.334 ms.
Severe n12 seed29: reference 312, LB1 root 82, LB2 root 243; LB1 hits 100000 nodes, LB2 proves optimum with 4198 nodes in 270.181 ms. On original n14 seed17 L1, LB2 completes with 11406 nodes in 650.697 ms. These are not matched-budget speed comparisons against R02 commercial engines, nor proof of industrial scaling.

## Reproduction and limitations
Run r03_bounds.py with OR-Tools==9.15.6755 and the sibling R02 folder. Outputs: r03-cases.json, r03-results.csv, r03-plans.json, r03-summary.json. Results stored from actual execution; timings may vary. No native UADIE implementation, commercial solver tests, formal external proof certificate or industrial data. Independent reviewer should try to falsify LB2, especially at time boundaries and noninteger units. Next compare known Lagrangian and time-indexed LP bounds; investigate hybrid gating of LB2 and stronger exact knapsack/assignment relaxations, longer horizons and larger n. Remain in L0-L1 until reviewed.
References: Potts and Van Wassenhove (1985), A Branch and Bound Algorithm for the Total Weighted Tardiness Problem, https://doi.org/10.1287/opre.33.2.363 ; survey https://www.sciencedirect.com/science/article/pii/0166218X9090103J. Literature context only, not a claim of reproducing their exact algorithm.
