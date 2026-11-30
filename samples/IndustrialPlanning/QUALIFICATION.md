# Industrial planning qualification

The baseline is the synthetic enclosure plant in [factory.json](factory.json). All cases share material, site, day, machine, crew, electricity, procurement, inventory, transport, budget and order-service equations. The raw input SHA-256 is `6c90e9058e8ac54f85d7ff2183fb75dd1de264f02e3a0f36908b90abd6548f0e`. Objectives below are USD including an explicit penalty of 21 per unserved standard unit. The priority order requires delivery of all 48 units in the baseline. It rises to 60 in the combined case.

| Case | Objective | Standard order served | Exact evidence |
|---|---:|---:|---|
| Baseline | 807.5 | 32 / 32 | Optimal |
| Main machine outage | 1072.3 | 13 / 32 | Optimal |
| Supplier capacity reduction | 921.5 | 32 / 32 | Optimal |
| Higher steel price | 1009.4 | 32 / 32 | Optimal |
| Demand surge | 1310.5 | 49 / 60 | Optimal |
| Contract delivery arrives after production | 1010 | 32 / 32 | Optimal |
| Higher freight price | 1145 | 32 / 32 | Optimal |
| Smaller steel budget | 948 | 24 / 32 | Optimal |
| Shorter crew shift | 1174 | 4 / 32 | Optimal |
| Additional production line | 740 | 32 / 32 | Optimal |
| Release western stock to the distribution center | 728 | 32 / 32 | Optimal |
| Combined machine, crew, receipt and priority-demand changes | — | No feasible plan | Infeasibility certificate |

Each feasible case passed source replay against an exact lower bound and a separate fixture-specific enumeration of line quantities, warehouse releases and their economic consequences. For the compound shock, crew hours permit at most 25 new units, the western route at most 2 and the spot offer at most 20. Even their sum of 47 falls short of the priority order alone. Adding the second line reduces total objective by 67.5 while energy expenditure rises by 33 and raw expenditure rises by 24.

## Measured synthetic runs

One Linux x64 .NET 10 Release test invocation passed 59 CLI tests. The timings below cover admission, solve, evidence encoding/decoding and independent replay. Fixture construction and source serialization precede the timer. Peak memory is the process high-water mark over a shared test process, including earlier tests. These are single-run observations on the VPS, without a latency guarantee.

| Annual study | Orders | Activities | Source bytes | Evidence bytes | Time | Process peak | Exact objective |
|---|---:|---:|---:|---:|---:|---:|---:|
| 60 SKUs, 365 days, 1,250,000 kg per order, independent offers | 21,900 | 65,700 | 16,216,255 | 2,231,796 | 3,164 ms | 375 MiB | 35,587,500,000 |
| 365 days of linked procurement, assembly, workforce, stock carry and dispatch | 365 | 1,459 | 523,831 | 72,914 | 79 ms | 376 MiB | 2,920,000 |

The first workload's exact result is also checked against the closed-form cost of the two cheapest offers. The coupled workload checks the published objective against an analytic cost of 8 per finished unit. The independent catalog workload does not measure the search time of an arbitrary integrated MIP.

## Reproduction

```bash
dotnet restore tests/Cli/WowDi.Cli.Tests.csproj --locked-mode
dotnet test tests/Cli/WowDi.Cli.Tests.csproj --no-restore -c Release --logger 'console;verbosity=detailed'
```

For individual revisions, apply a patch in [scenarios](scenarios), solve, then replay the saved evidence using the commands in the [guide](README.ar.md). The tests also cover an integer plan with objective 4 and certified relaxation bound 1.5, tampered evidence, stale scenario binding, wrong material units, order-only input, exact workbook decimals and the 1900/1904 Excel calendars. Operational validation against historical customer ERP and actual dispatches remains open.

## Source binding and three-level ERP continuation
Baseline 902f2e4 independently restored with locked dependencies and 59/59 CLI tests. Final 68/68 CLI plus 13/13 existing evidence tests. Both four-sheet XLSX calendars verified. Exact dated conversion fixture: 2 cartons * 12 ea/carton = 24 ea; EUR1 * USD1.5/EUR per activity, objective USD36, proven. Missing rates cause NeedsData, duplicate/missing keys and stale ERP evidence are refused. All 11 published changes plus the baseline and the added shared crew interaction were independently replayed: 12 optimal, 1 infeasible. New-line+short-shift objective1114, cash526, penalty588, crew30, standard delivery4. Combined outage contradiction margin13; no feasible plan published. No real customer data.

| Simulation | Orders | Activities | Import wall/RSS KiB | Solve+save wall/RSS KiB | Independent replay wall/RSS KiB | Evidence bytes | Exact objective |
|---|---:|---:|---|---|---|---:|---:|
| Independent annual CSV, 8 SKUs/2 sites | 5840 | 17520 | 1.92s / 140864 | 1.21s / 114504 | 0.99s / 100972 | 574894 | 759200 |
| Shared daily factory capacity, 2 SKUs/2 sites | 1460 | 2920 | 0.84s / 88420 | 0.66s / 84624 | 0.57s / 74648 | 208150 | 1022000 |
| Small integer gap fixture | 1 | 2 | JSON | 0.44s / 62532 | 0.35s / 56616 | 331 | 4 (bound 1.5) |

Measurements are separate processes, offline Linux, one CPU quota, 1400MiB outer scope, include CLI startup and admission. Both annual objectives equal independent exact lower bounds and closed-form oracles. The integer fixture is CertifiedGap (absolute 2.5), not a proof of optimality. Local industrial S10 archive/reopen with the original coupled annual ERP source: 1.29s / 111680KiB and 1.15s / 106416KiB, same evidence identity. No UDIR/Service/Jobs or production governance claim. See research/IndustrialProductIntegration/industrial-source-qualification for reproducible scripts and full synthetic scenario reports.
