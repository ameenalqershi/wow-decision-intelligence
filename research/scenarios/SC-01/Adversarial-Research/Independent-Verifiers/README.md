# SC-01 independent verifiers (C#), 2026-12-11

Research tool, not product code. It is part of the audit of R01–R04 recorded in [../../STATUS.md](../../STATUS.md).

## What it is
`ScheduleOracle/Program.cs` is a Pareto-label subset DP for SC-01 L0–L1. That covers one machine, integer ticks, monotone cumulative supply consumed at start, fixed outages and nonnegative weighted tardiness. It is written from the model in [../../01-R01-mathematical-study.md](../../01-R01-mathematical-study.md) and shares no code with the Python harnesses.

- **Search:** it processes subsets layer by layer, ordered by popcount. A label (t1,z1) dominates (t2,z2) for the same subset when t1≤t2 and z1≤z2. It uses no bounds and no heuristics.
- **Schedule check:** it reconstructs the optimal schedule from the final labels. A separate tick verifier then checks occupancy, outages, cumulative material and the horizon, and recomputes the objective.
- **Validity:** the method is exact under R01's assumptions. These are monotone supply, nonnegative weights and a single machine.

## Reproduce
```
cd ScheduleOracle
dotnet run -c Release --project Oracle.csproj -- ../../../R04/r04-cases.json > oracle-r04-results.csv
python -I compare.py
```
.NET 8 SDK or later. `RollForward=Major` lets it run on .NET 10 as well. `compare.py` uses only the standard library. It checks:
1. Every R04 reference, completed search value and lower bound against the oracle.
2. The re-run in `../Reproduction/2026-12-11/` against the committed R02–R04 results.

## Results
- **Coverage:** all 64 R04 cases. 61 are feasible and 3 infeasible. All 64 schedules pass the verifier. The slowest case (n=20) took 2.0 s on this workstation.
- **Agreement:** 0 disagreements with any recorded reference, any completed B&B result, or any of LB1, LB2, LB3 and the rational certificate.
- **Cases now closed:** `R04-severe-n16-s17` = 198 and `R04-severe-n16-s29` = 464. Their optimality was previously pending; 464 is 5 below the SCIP incumbent of 469. The run also confirms `R04-severe-n18-s29` = 330.

## Re-run of R02–R04 (`../Reproduction/2026-12-11/`)
Run with Python 3.12.12 and OR-Tools 9.15.6755 in an isolated venv, on a copy of the folders so the committed evidence was not overwritten.

- **Inputs:** the generated case files are byte-identical to the committed ones.
- **R02:** all objective values are identical.
- **R03:** root bounds are identical. Node counts on the 36 cases where every mode completed are identical.
- **R04:** LB1, LB2, LB3, the certificates and the λ/μ prices are identical. `r04_verify.py` reports 61 certificates, 25,595 column inequalities and 250 plans.
- **Differences:** the only differences are optimal→limited, or optimal→feasible, statuses. They come from wall-clock limits (0.8 s B&B, 2 s solvers) on a slower machine. Status under a wall-clock budget is therefore not reproducible verbatim. Use node budgets for algorithm comparisons and report time separately.

## HCount: independent counter for the R36/R37 hypergraph models
`HCount/Program.cs` counts the complete assignments of a model `(rows, caps, nogoods)` inside a query domain. A complete assignment picks one option per operation. It is counted when the summed loads stay within every capacity and no nogood clause is fully matched.

- **Method:** DFS over operations. A branch is pruned only when the current load plus the suffix minimum load of the remaining domain options would exceed a capacity. Each clause is checked when its last operation is assigned. Counts use BigInteger.
- **Exactness:** when the node cap is not reached, the count is exact. The pruning rule is necessary, so it never drops a feasible assignment.
- **Witness check:** the first witness found is re-verified from scratch.
- **Independence:** it reads only the neutral JSON written by `export_hyper.py` and shares no code with the bundle. That script uses the bundle's generator only to rebuild the archived models, and it asserts each model's SHA-256 fingerprint.

```
cd ../../Research-R05-R37
python -I ../Adversarial-Research/Independent-Verifiers/export_hyper.py OUT
dotnet run -c Release --project ../Adversarial-Research/Independent-Verifiers/HCount/HCount.csproj -- OUT/r36-n32.json [node_cap]
```

Results on 2026-12-11:
- R36 n24 = 6,337 (26 ms) and n32 = 1,623,790 (1.0 s), exactly as archived.
- R37 n250 seed 173901 query 2: 0 feasible assignments out of 10010481619477187123164749378355200000000. The search completed after 706,224 nodes (0.5 s), which confirms the archived impossibility claim.

The check of the remaining R37 rows is recorded in [../../STATUS.md](../../STATUS.md).

## Limits
- Exponential in n. It is a reference oracle, not a scalable solver.
- Not valid as-is for sequence-dependent setup, several machines, perishable inventory or negative weights.
- C# and Python timings are not comparable as algorithm evidence.
