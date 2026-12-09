# SC-01 / R04 — Exact knapsack, rational dual bounds and dominance

Status: executed research, independent team review pending. Scope L0-L1 only, no production changes. Baseline [R03](../R03/03-R03-capacity-bound.md).

## 1. Exact capacity bound (LB3)
Use R03 notation. For each tick u, due set D and eligible due jobs E with earliest individual completion <=u. Let K be machine availability in [t,u). Replace fractional knapsack F by integer knapsack FI: maximize sum(w_i x_i), sum(p_i x_i)<=K, x_i in {0,1}. LB3=z+sum_u(D_weight(u)-FI(u)). Actual completed due jobs form a feasible knapsack selection, so their weight <=FI; FI<=floor(F) with integer weights. Hence LB1<=LB2<=LB3<=optimal suffix+z. Independent per-tick relaxations do not enforce a consistent sequence. Standard descending-capacity DP, O(H*n*Kmax) per node, pseudo-polynomial. Manual example (p=2,d=2,w=4,3,2) gives LB1=0, LB2=12, LB3=14, optimum 14.

## 2. LP relaxation and independently checked rational Lagrangian bound
At root let feasible start columns (i,s) exclude outage-overlapping placements. c_is=w_i max(0,s+p_i-d_i). Relax binary start variables to nonnegative reals, preserving one start per job and machine capacity and material prefix constraints. For any nonnegative prices lambda_u,mu_u, define
alpha_i=min_s [c_is+sum_{u=s}^{s+p_i-1}lambda_u+q_i sum_{u=s}^{H-1}mu_u].
L=sum_i alpha_i - sum_u lambda_u - sum_u mu_u A(u).
Proof: for any feasible assignment sum_i alpha_i<=Z+sum lambda_u occupancy(u)+sum mu_u consumption(u)<=Z+sum lambda_u+sum mu_u A(u). Thus L<=Z. Integer objective permits ceil(L), and max(0,ceil(L)) is valid for nonnegative weights. No optimality assumption about multipliers needed.
Use GLOP LP duals only to propose prices, quantize to nonnegative integer numerators at denominator 10000, recompute every alpha and L with integer arithmetic. Independently verify every column inequality and numerator from case data. This is an exact arithmetic certificate for a lower bound, NOT a certificate of optimality except when it equals a verified feasible objective; no infeasibility certificate exported from GLOP. Reference certificate schema: lambda_, mu, alpha, scale, num, cert. 61 certificates, 25,595 column inequalities verified. 3 infeasible instances returned no LP certificate. Certificate strictly stronger than LB3 at 43/64 roots (denominator includes infeasible cases). No claim to reproduce Potts and Van Wassenhove's exact algorithm.

## 3. Dominance and adaptive pruning
At identical remaining subset, completed set and material consumption coincide. State (t1,z1) dominates (t2,z2) if t1<=t2 and z1<=z2; earlier state can wait and execute the same feasible continuation. Valid with monotone exogenous material, fixed machine and nonnegative tardiness weights; not directly valid with setup history, perishable inventory or other stateful constraints. Keep Pareto labels by remaining subset. Search modes: fractional=LB1 then LB2; integer=LB1/LB2/LB3; dom=LB1/LB2+Pareto; adaptive=dominance, LB1, LB2 for >=5 remaining jobs, selective LB3 for 5..8 remaining and UB-z-LB2<=sum remaining weights; root rational bound if closes incumbent. Thresholds are exploratory, not tuned/validated on held-out data.

## 4. Execution
58 R03 cases + six new severe supply cases at n=16,18,20, seeds17/29; initial floor(Q/10), receipt floor(Q/4) at 8, balance at16, H=sum p+24. Full generated inputs stored. Identical ATC incumbent/branch order, 0.8s or 100000 visited nodes per mode, serial on VPS; LP root solve is separate, not included in search time, and adaptive can use its result. Python research only; OR-Tools 9.15.6755. 1263 nonterminal states cross-checked against suffix enumeration (shares earliest-fit), 250 recorded schedules separately verified for feasibility and objective. 61 exact rational root certificates independently verified with r04_verify.py. No solver trust needed for those inequalities. 3 infeasible cases have no LP certificate. Single timing run, no generalized performance ranking.

| Mode | Optimal | Infeasible | Limited | Median ms |
|---|---:|---:|---:|---:|
| Fractional |55|3|6|4.417|
| Integer |55|3|6|9.9045|
| Dominance |57|3|4|3.155|
| Adaptive |55|3|6|6.295|

On the 58 common completed cases, nodes 102087 / 34910 / 25834 / 24373 respectively; total search ms 4078.952 / 5065.419 / 1097.816 / 1536.177. Dominance reduces nodes 74.69% and measured search time 73.09% vs fractional. Integer bound strictly stronger at 40/64 roots, but slower on common subset; adaptive visits fewer nodes than dominance but is slower and completes fewer cases under the time limit. Thus favor dominance+fractional for next reference; do not claim adaptive wins. Larger problems remain difficult.

## 5. Six larger cases / independent checks
Initial SCIP 2s: 3 optimal values (245,486,510), 3 feasible-only. Additional SCIP 10s with three parallel independent instances (qualification, not timing benchmark): n16 s17 incumbent198, bound195.44877473068445; n16 s29 incumbent469, bound457.6619310980804; n18 s29 optimal330. In both n16 cases dominance search completed with 198 and 464 respectively. The latter improves the verified SCIP incumbent by 5, but SCIP did not independently prove either optimum; label these B&B-completed, independent optimality pending. n18/n20 search modes all limited; do not infer scalability. Follow-up outputs stored separately; initial CSV preserved. Of 64 cases, 62 have independent reference statuses (59 feasible optimum and 3 infeasible), two independent optimum checks pending. No complete search-tree certificate exported. 250 initial verified plans excludes the three extra verified follow-up plans.

## 6. Reproduce / remaining
Run r04_study.py with OR-Tools==9.15.6755 and sibling R02/R03 dirs, then r04_verify.py (stdlib; avoid Python -O because assertions are checks). Follow-up script uses SCIP 10s and is stored separately. Files include all inputs, results, schedules, certificates, summary and verification output. Next: stronger Lagrangian multipliers and reduced-cost fixing, independent DP cross-check for both unresolved cases, larger held-out cases and repeated timings, then review L0-L1 before L2. No ERP data, production engine modifications, novelty claim or industrial superiority.
Literature: Potts & Van Wassenhove, A Branch and Bound Algorithm for the Total Weighted Tardiness Problem (1985), https://doi.org/10.1287/opre.33.2.363 ; survey https://www.sciencedirect.com/science/article/pii/0166218X9090103J .
