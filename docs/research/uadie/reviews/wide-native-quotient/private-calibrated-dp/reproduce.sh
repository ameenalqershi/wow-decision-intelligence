#!/usr/bin/env bash
set -euo pipefail
umask 077
repo="$(git -C "$(dirname "$0")" rev-parse --show-toplevel)"
cd "$repo"
p=docs/research/uadie/reviews/wide-native-quotient
a="$repo/$p/private-calibrated-dp"
out="$(mktemp -d /root/uadie-calibrated-reproduction.XXXXXX)"
echo "Local output: $out"
scope(){ systemd-run --user --scope --quiet -p MemoryMax=768M -p CPUQuota=100% timeout "$1" taskset -c 5 "${@:2}"; }
export LD_LIBRARY_PATH=/root/.nuget/packages/highs.native/1.16.0/runtimes/linux-x64/native
scope 120s dotnet build "$p/WideNativeQuotient.csproj" -c Release --no-restore --nologo
dll="$repo/$p/bin/Release/net10.0/WideNativeQuotient.dll"
scope 120s dotnet "$dll" gap-mps-control "$a/imported/mps-control/mps" "$out/public-histories" > "$out/mps-results.jsonl"
scope 120s dotnet "$dll" gap-early-industrial /root/uadie-industrial.jvWuX3 > "$out/industrial-admission.jsonl"
scope 120s dotnet "$dll" gap-calibrated-generate "$out/generated"
mkdir "$out/fresh-histories"
for h in 8 9 10 11 20 21 22 23; do cp "$out/generated/$h.json" "$out/fresh-histories/"; done
for cohort in fresh public; do
 reps=2; if [[ "$cohort" == public ]]; then reps=1; fi
 scope 180s node "$a/compare.mjs" "$dll" "$out/$cohort-histories" "$out/$cohort" "$cohort" "$reps"
 for run in "$out/$cohort"/g*; do scope 120s dotnet "$dll" gap-cold-deadline-replay "$out/$cohort-histories" "$run" > "$run/replay.json"; done
done
node "$a/summarize.mjs" "$out"
echo "Results: $out/summary.json"
