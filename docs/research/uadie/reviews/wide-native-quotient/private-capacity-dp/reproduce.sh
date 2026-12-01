#!/usr/bin/env bash
set -euo pipefail
umask 077
repo="$(git -C "$(dirname "$0")" rev-parse --show-toplevel)"
cd "$repo"
p=docs/research/uadie/reviews/wide-native-quotient
a="$p/private-capacity-dp"
out="$(mktemp -d /root/uadie-dp-reproduction.XXXXXX)"
echo "Local evidence: $out"
scope(){ systemd-run --user --scope --quiet -p MemoryMax=768M -p CPUQuota=100% timeout "$1" taskset -c 5 "${@:2}"; }
export LD_LIBRARY_PATH=/root/.nuget/packages/highs.native/1.16.0/runtimes/linux-x64/native
scope 120s dotnet build "$p/WideNativeQuotient.csproj" -c Release --no-restore --nologo
dll="$repo/$p/bin/Release/net10.0/WideNativeQuotient.dll"
git show 47b7fd0:"$p/private-revision-transport/study.jsonl" > "$out/regression-source.jsonl"
cmp "$out/regression-source.jsonl" "$a/regression-source.jsonl"
scope 120s dotnet "$dll" gap-dp-regression "$out/regression-source.jsonl" > "$out/regression.jsonl"
scope 120s dotnet "$dll" gap-dp-audit > "$out/audit.jsonl"
scope 120s dotnet "$dll" gap-dp-branch-audit > "$out/branch.jsonl"
scope 120s dotnet "$dll" gap-dp-directed > "$out/directed.jsonl"
scope 120s dotnet "$dll" gap-dp-generate "$out/histories"
scope 240s node "$a/compare.mjs" "$dll" "$out"
scope 120s dotnet "$dll" gap-dp-qualification-replay "$out" > "$out/replay.json"
scope 120s node "$a/deadline-audit.mjs" "$dll" "$out/deadline" "$out/histories/0.json" > "$out/deadline.jsonl"
scope 120s dotnet "$dll" gap-dp-deadline-replay "$out/deadline" "$out/histories/0.json" > "$out/deadline-replay.json"
node "$a/summarize.mjs" "$out" > "$out/summary-stdout.json"
echo "Results: $out/qualification-summary.json"
