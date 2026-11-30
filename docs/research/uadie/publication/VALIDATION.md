# Verification and reproducibility

Requirements: Linux, .NET SDK 10, Bash, NuGet packages referenced by the C# project
(Google.OrTools and native dependencies). Restore uses standard NuGet configuration.
The algorithms and independent mathematical verifiers are C#; Bash/Node are
experiment orchestration, historical scripts are not production components.

From the repository root:

```bash
bash docs/research/uadie/publication/verify.sh
sha256sum -c docs/research/uadie/SHA256SUMS
```

The script builds the laboratory, reruns nine deterministic mathematical audits
(affine, side, modular, divisibility, pair, packed, root DP, branch DP and directed
suffix DP), historical 96-case regression, P01 file importer/HiGHS controls,
and replays the eight latest calibrated-stress groups (96 recorded runs).
It leaves outputs in a new temporary directory. This is a bounded smoke and
mathematical validation suite, not rerunning every historical benchmark.

For full latest matched-grant comparison, Node.js 22+ is required (Map.groupBy).
Use the archived inputs and coordinator directly:

```bash
p=docs/research/uadie/reviews/wide-native-quotient
a="$p/private-calibrated-stress"
dll="$PWD/$p/bin/Release/net10.0/WideNativeQuotient.dll"
out="$(mktemp -d)"
node "$a/compare.mjs" "$dll" "$PWD/$a/histories" "$out" stress 1
for run in "$out"/g*; do
  dotnet "$dll" gap-cold-deadline-replay "$a/histories" "$run"
done
node "$a/summarize.mjs" "$out"
```

Compare with the archived [summary](../reviews/wide-native-quotient/private-calibrated-stress/trials/summary.json).
Timing varies with CPU, memory, OS and process startup; the original tests used
one pinned CPU, a 768 MiB cgroup, and a 1000ms outer deadline. The portable script
does not assume the original CPU ID or systemd user session. No external data
is fetched by the evidence replay. External GAP/industrial experiments require
the original independently obtained source data with verified hashes and confirmed
terms. Historical server-specific reproduce.sh files and local baseline paths
are retained as protocols; not all are portable. The archived regression-source
file replaces the need to fetch a private historical Git commit.

Review each route's protocol.md, proof.md, results.md and raw logs in
reviews/wide-native-quotient. The dashboard metrics, negative results and
independent replay counts accompany the source. GEN20 remains excluded.

The publication checkout itself passed the selected suite. See
[verification records](verification/README.md), including mathematical audit
summaries and both MPS controls. For a pre-restored environment set
UADIE_NO_RESTORE=1 to skip restore in verify.sh.
