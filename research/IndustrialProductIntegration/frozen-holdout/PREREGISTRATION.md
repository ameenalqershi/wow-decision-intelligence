# UADIE-R23 — preregistration for industrial holdout
Engine baseline: 996841b75a9aec28c10aae8bd6393824c0a0b2f0.
Status: protocol only; datasets not yet frozen, no evaluation results.

## First campaign
Use independently enumerated small capacitated transportation models with three orders and three lots; integral demands/capacities and explicit eligibility. For this limited bipartite flow family, total unimodularity gives an integral optimum for linear objectives. Do not generalize this oracle to arbitrary integer or coupled models.

Families: purchase cost, weighted expiry, and deliberate infeasibility. Reserve calibration seeds 10100–10101, 10200–10201, 10300–10301 and evaluation seeds 90100–90103, 90200–90203, 90300–90303 respectively. Previously published FEFO cases are development fixtures, not evaluation data. Before executing any calibration, commit the generator version, all canonical source hashes, family and split membership, seed list, runtime/build identity, oracle version and this protocol. Do not tune against evaluation instances. Record who can access the frozen set and when it is exposed; independent reviewer should verify separation.

## Predeclared acceptance
For each valid case, compare the separate verifier's status and exact bound/objective against the enumeration oracle; reject any false optimality or infeasibility claim. Required pass rate is 100% for this bounded family. Solve budget 10 seconds, external process limit 30 seconds per stage; any timeout, missing proof, invalid result or nonzero exit is a failure, not an omitted case. Save source and proof hashes, wall/CPU time, peak RSS, proof bytes, output and errors for every trial. Keep negative results and freeze metadata in the repository. No threshold modification after observing evaluation; a changed implementation requires a new campaign and fresh seeds.

## Scope and remaining gates
This is a preregistration, not a sealed manifest. Freeze actual data and generator before running the campaign. Independently review the oracle and custody. Extend coverage to the other qualified research families, including general LP/MIP, decomposition, industrial scheduling, uncertainty, memory and proof governance. Only close #266 after full campaign coverage and independent review.
