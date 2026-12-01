#!/bin/bash
set -eu
umask 077
p=$(cd "$(dirname "$0")/../../.." && pwd)
d="$p/research/IndustrialProductIntegration/evidence-qualification"
export WOWDI_UADIE_ENABLED=true
export WOWDI_UADIE_DOTNET=/usr/bin/dotnet
export WOWDI_UADIE_BOOTSTRAP="$p/src/Runtime.WorkerBootstrap/bin/Release/net10.0/WowDi.Runtime.WorkerBootstrap.dll"
export WOWDI_UADIE_WORKER="$p/apps/Uadie.Worker/bin/Release/net10.0/WowDi.Uadie.Worker.dll"
self="/sys/fs/cgroup$(cut -d: -f3 /proc/self/cgroup)"
test "$(basename "$self")" = supervisor
export WOWDI_UADIE_CGROUP="$(dirname "$self")"
printf '+cpu +memory +pids' > "$WOWDI_UADIE_CGROUP/cgroup.subtree_control"
out="$1"; mkdir "$out"
cli="$p/apps/Cli/bin/Release/net10.0/wowdi.dll"
h="$d/harness/bin/Release/net10.0/EvidenceHarness.dll"
source="$p/research/IndustrialProductIntegration/csv-qualification/factory.csv"
dotnet "$cli" model import "$source" --output "$out/model.udir.json" --format json > "$out/import.json"
started=$(date -u +%Y-%m-%dT%H:%M:%S.%NZ)
dotnet "$cli" solve "$out/model.udir.json" --run-id s10-test --evidence "$out/decision.json" --time-limit 30 --memory-limit 256 --format json > "$out/solve.json"
finished=$(date -u +%Y-%m-%dT%H:%M:%S.%NZ)
dotnet "$h" store "$out/workspace" "$source" "$out/model.udir.json" "$out/decision.json" "$out/solve.json" "$started" "$finished" > "$out/store.json"
cp -a "$out/workspace" "$out/restored"
dotnet "$h" reopen "$out/restored" > "$out/replay.json"
node -e 'let f=require("fs"),p=process.argv[1],a=JSON.parse(f.readFileSync(p+"/store.json")),b=JSON.parse(f.readFileSync(p+"/replay.json"));if(a.key.EvidenceId!==b.key.EvidenceId||a.Incumbent!=="151"||b.Bound!=="151")process.exit(1);console.log(JSON.stringify({store:a,replay:b}))' "$out"
test -z "$(find "$WOWDI_UADIE_CGROUP" -maxdepth 1 -name 'wowdi-*' -print)"
