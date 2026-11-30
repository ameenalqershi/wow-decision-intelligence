#!/usr/bin/env bash
set -euo pipefail
umask 077
repo="$(git -C "$(dirname "$0")" rev-parse --show-toplevel)"
cd "$repo"
p=docs/research/uadie/reviews/wide-native-quotient
a="$repo/$p/private-calibrated-stress"
out="$(mktemp -d /root/uadie-calibrated-stress-reproduction.XXXXXX)"
scope(){ systemd-run --user --scope --quiet -p MemoryMax=768M -p CPUQuota=100% timeout "$1" taskset -c 5 "${@:2}"; }
scope 120s dotnet build "$p/WideNativeQuotient.csproj" -c Release --no-restore --nologo
dll="$repo/$p/bin/Release/net10.0/WideNativeQuotient.dll"
scope 120s dotnet "$dll" gap-calibrated-stress-generate "$out/generated"
mkdir "$out/histories"
for h in 6 7 8 9 10 11 18 19 20 21 22 23; do cp "$out/generated/$h.json" "$out/histories/"; done
scope 180s node "$a/compare.mjs" "$dll" "$out/histories" "$out/trials" stress 1
for run in "$out/trials"/g*; do scope 120s dotnet "$dll" gap-cold-deadline-replay "$out/histories" "$run" > "$run/replay.json"; done
node "$a/summarize.mjs" "$out/trials"
echo "Results: $out/trials/summary.json"
