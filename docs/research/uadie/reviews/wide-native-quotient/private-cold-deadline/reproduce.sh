#!/usr/bin/env bash
set -euo pipefail
umask 077
repo="$(git -C "$(dirname "$0")" rev-parse --show-toplevel)"
cd "$repo"
p=docs/research/uadie/reviews/wide-native-quotient
a="$repo/$p/private-cold-deadline"
out="$(mktemp -d /root/uadie-cold-reproduction.XXXXXX)"
echo "Local output: $out"
scope(){ systemd-run --user --scope --quiet -p MemoryMax=768M -p CPUQuota=100% timeout "$1" taskset -c 5 "${@:2}"; }
old="$(cat "$a/before-runtime.txt")/WideNativeQuotient.dll"
sha256sum -c "$a/before-binary.sha256"
scope 120s dotnet build "$p/WideNativeQuotient.csproj" -c Release --no-restore --nologo
dll="$repo/$p/bin/Release/net10.0/WideNativeQuotient.dll"
scope 400s node "$a/compare.mjs" "$old" "$dll" "$a/histories" "$out" 3
scope 120s dotnet "$dll" gap-cold-deadline-replay "$a/histories" "$out" > "$out/replay.json"
node "$a/summarize.mjs" "$out" > "$out/summary-stdout.json"
echo "Results: $out/summary.json"
