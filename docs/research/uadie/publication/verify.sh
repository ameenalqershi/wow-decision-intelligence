#!/usr/bin/env bash
set -euo pipefail
repo="$(git -C "$(dirname "$0")" rev-parse --show-toplevel)"
cd "$repo"
p=docs/research/uadie/reviews/wide-native-quotient
out="$(mktemp -d "${TMPDIR:-/tmp}/uadie-verification.XXXXXX")"
echo "Evidence: $out"
build_args=(); if [[ "${UADIE_NO_RESTORE:-0}" == 1 ]]; then build_args+=(--no-restore); fi
dotnet build "$p/WideNativeQuotient.csproj" -c Release --nologo "${build_args[@]}"
dll="$repo/$p/bin/Release/net10.0/WideNativeQuotient.dll"
if [[ -d "${HOME}/.nuget/packages/highs.native/1.16.0/runtimes/linux-x64/native" ]]; then
 export LD_LIBRARY_PATH="${HOME}/.nuget/packages/highs.native/1.16.0/runtimes/linux-x64/native${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}"
fi
for audit in matrix-affine-audit matrix-affine-side-audit matrix-modular-audit matrix-divisibility-audit matrix-pair-audit matrix-packed-audit gap-dp-audit gap-dp-branch-audit gap-dp-directed; do
 dotnet "$dll" "$audit" > "$out/$audit.jsonl"
 tail -1 "$out/$audit.jsonl"
done
dotnet "$dll" gap-dp-regression "$p/private-capacity-dp/regression-source.jsonl" > "$out/regression.jsonl"
tail -1 "$out/regression.jsonl"
dotnet "$dll" gap-mps-control "$p/private-calibrated-dp/imported/mps-control/mps" "$out/public-histories" > "$out/mps.jsonl"
for run in "$p/private-calibrated-stress/trials"/g*; do
 dotnet "$dll" gap-cold-deadline-replay "$p/private-calibrated-stress/histories" "$run" > "$out/$(basename "$run").json"
 cat "$out/$(basename "$run").json"
done
echo "All selected mathematical audits and latest evidence replays completed."
