# ERP field mapping qualification — #260
Base: d71ddfcc9c4d3862c44f83bf99c4a3a587f32517. Synthetic fixtures only. The mapping manifest declares tenant/model/revision, table columns or constants, date/decimal formats, dated rational unit and currency conversions and optional expected file hashes. Planning imports dated order prices, metric rates and eligible lots; scheduling imports machine/worker calendars, maintenance policies and sensor readings. Missing prices remain missing, not zero. Source snapshots bind raw file hashes and manifest identity; normalized models and proof replay remain separate from the importer.

```mermaid
flowchart TD
 A[CSV or XLSX and mapping manifest] --> B[Snapshot and hash]
 B --> C[Validate columns and exact conversions]
 C --> D[Normalized planning or scheduling model]
 D --> E[Solver]
 E --> F[Independent verifier]
 D --> F
 F --> G[Verified verdict or rejection]
```

Reproduce after Release CLI build: `bash research/IndustrialProductIntegration/erp-mapping/qualify.sh /absolute/new-output-directory`. The script runs separate CLI import, solve and replay processes with 120-second per-command timeout and records wall/user/system time, peak RSS and proof sizes. `check.mjs` checks exact expected objectives, bounds, totals, and CSV/XLSX normalized equivalence excluding source identity. Run `dotnet test tests/Cli/WowDi.Cli.Tests.csproj -c Release` for regression and adversarial cases. Independent rerun: 30/30 focused tests, 248/248 CLI tests; five replay cases passed. See independent-summary.json for measured results. Annual synthetic case: 5,840 orders, 17,520 activities, 23,360 rate-source records, exact net-cost -99,280,000 and equal lower bound. No claim of real factory savings, live ERP integration, production security, Windows qualification or general solver scalability. Local file snapshots are not a transactional live ERP feed. FEFO and live synchronization remain separate issues #265 and #269.
