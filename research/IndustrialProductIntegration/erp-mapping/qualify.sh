#!/usr/bin/env bash
set -euo pipefail
umask 077
root=$(cd "$(dirname "$0")/../../.." && pwd)
out=$(realpath -m "$1")
mkdir "$out"
cd "$root"
cli=(dotnet apps/Cli/bin/Release/net10.0/wowdi.dll study)
sample=samples/IndustrialPlanning/erp-mapped
experiment=research/IndustrialProductIntegration/erp-mapping
measure() {
    local name=$1
    shift
    /usr/bin/time -f '%e %U %S %M' -o "$out/$name.time" timeout 120s "${cli[@]}" "$@" --format json >"$out/$name.json"
}
for format in csv xlsx; do
    p="$sample/planning-$format.json"
    s="$sample/schedule-$format.json"
    measure "planning-$format-import" import-erp "$p" --output "$out/planning-$format.source"
    measure "planning-$format-solve" solve-erp "$p" --goal min-net-cost --evidence "$out/planning-$format.proof"
    measure "planning-$format-replay" verify-erp "$p" --evidence "$out/planning-$format.proof"
    measure "schedule-$format-import" schedule-import-erp "$s" --output "$out/schedule-$format.source"
    measure "schedule-$format-solve" schedule-solve "$s" --erp --evidence "$out/schedule-$format.proof"
    measure "schedule-$format-replay" schedule-verify "$s" --erp --evidence "$out/schedule-$format.proof"
done
generator=research/IndustrialProductIntegration/industrial-source-qualification/generate-annual.mjs
node "$generator" "$out/annual" independent >"$out/base-generator.json"
node "$experiment/annual.mjs" "$out/annual"
manifest="$out/annual/mapping.json"
measure annual-import import-erp "$manifest" --output "$out/annual.source"
measure annual-solve solve-erp "$manifest" --goal min-net-cost --seconds 90 --evidence "$out/annual.proof"
measure annual-replay verify-erp "$manifest" --evidence "$out/annual.proof"
node "$experiment/check.mjs" "$out" >"$out/summary.json"
