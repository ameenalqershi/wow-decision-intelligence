# R23 — first frozen industrial holdout campaign
Frozen commit: 34c54a21fecb4814730e9e3b54d4884941c353e9.
Engine baseline: 996841b75a9aec28c10aae8bd6393824c0a0b2f0, Release, .NET SDK 10.0.115.
No engine, source, oracle or acceptance rule was changed after freezing.

| Split | Planned | Passed | Failed | Timeout |
|---|---:|---:|---:|---:|
| Calibration | 6 | 6 | 0 | 0 |
| Evaluation | 12 | 12 | 0 | 0 |

Twelve exact optimal certificates and six infeasibility certificates independently verified. All 18 source hashes matched the frozen manifest and proof source identity. Exact objectives and bounds agreed with the enumeration oracle in all feasible cases. Both splits contain cost, expiry and deliberate capacity shortage models.

Across both splits (18 trials), solve subprocess mean wall time 0.614s, maximum 0.890s, peak RSS maximum 66292 KiB; verify mean 0.502s, maximum 0.820s, peak RSS maximum 60176 KiB. Proof sizes 366–582 bytes. These measurements include process startup and are not production-scale benchmarks. All raw outputs, proof files, exit codes and resource logs are in results/.

## Limitations
This is a preregistered, unblinded engineering holdout, not independent third-party custody. The C# oracle is independent of solver code but authored in the same session. The models are tiny, synthetic, single-day capacitated transportation instances; the infeasible family tests deliberate total capacity shortage, not every infeasibility mechanism. The oracle relies on integrality of this restricted flow polytope. The assembly checksum list pins the exact original host build using absolute paths; replay on another host requires a separately recorded build identity, not silent changes to the frozen manifest. Broader LP/MIP, decomposition, scheduling, uncertainty, memory and proof governance campaigns and an independent reviewer remain outstanding. Issue #266 remains Active.
