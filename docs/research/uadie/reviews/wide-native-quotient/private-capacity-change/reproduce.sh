#!/usr/bin/env bash
set -euo pipefail
umask 077
repo="$(git -C "$(dirname "$0")" rev-parse --show-toplevel)"
cd "$repo"
p=docs/research/uadie/reviews/wide-native-quotient
a="$repo/$p/private-capacity-change"
out="$(mktemp -d /root/uadie-capacity-change-reproduction.XXXXXX)"
echo "Local evidence: $out"
scope(){ systemd-run --user --scope --quiet -p MemoryMax=768M -p CPUQuota=100% timeout "$1" taskset -c 5 "${@:2}"; }
export LD_LIBRARY_PATH=/root/.nuget/packages/highs.native/1.16.0/runtimes/linux-x64/native
before="$(cat "$a/before-runtime-location.txt")/WideNativeQuotient.dll"
sha256sum -c "$a/before-binary.sha256"
scope 120s dotnet build "$p/WideNativeQuotient.csproj" -c Release --no-restore --nologo
after="$repo/$p/bin/Release/net10.0/WideNativeQuotient.dll"
mkdir -p "$out/regression/histories"
cp "$a/regression/histories/"*.json "$out/regression/histories/"
scope 120s dotnet "$after" gap-capacity-change-generate "$out/fresh/histories"
for s in regression fresh; do
 for v in before after; do
  runtime="$before"; if [[ "$v" == after ]]; then runtime="$after"; fi
  scope 180s node "$a/compare.mjs" "$runtime" "$out/$s/histories" "$out/$s/$v" "$v"
  scope 120s dotnet "$after" gap-capacity-change-replay "$out/$s/histories" "$out/$s/$v" "$s" > "$out/$s/$v/replay.jsonl"
 done
done
node "$a/summarize.mjs" "$out"
echo "Results: $out/summary.json"
