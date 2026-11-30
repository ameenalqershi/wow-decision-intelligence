#!/bin/bash
set -eu
p=$(cd "$(dirname "$0")/../../.." && pwd)
d="$p/research/IndustrialProductIntegration/csv-qualification"
export WOWDI_UADIE_ENABLED=true
export WOWDI_UADIE_DOTNET=/usr/bin/dotnet
export WOWDI_UADIE_BOOTSTRAP="$p/src/Runtime.WorkerBootstrap/bin/Release/net10.0/WowDi.Runtime.WorkerBootstrap.dll"
export WOWDI_UADIE_WORKER="$p/apps/Uadie.Worker/bin/Release/net10.0/WowDi.Uadie.Worker.dll"
self="/sys/fs/cgroup$(cut -d: -f3 /proc/self/cgroup)"
test "$(basename "$self")" = supervisor
export WOWDI_UADIE_CGROUP="$(dirname "$self")"
printf '+cpu +memory +pids' > "$WOWDI_UADIE_CGROUP/cgroup.subtree_control"
cli="$p/apps/Cli/bin/Release/net10.0/wowdi.dll"
out="$1"; mkdir "$out"
for n in factory quoted 12 16; do
 dotnet "$cli" solve "$d/$n.udir.json" --solver uadie-factory --run-id "csv-$n" --evidence "$out/$n.evidence.json" --time-limit 30 --memory-limit 256 --format json > "$out/$n.solve.json" || { cat "$out/$n.solve.json"; exit 1; }
 dotnet "$cli" decision verify "$d/$n.udir.json" --evidence "$out/$n.evidence.json" --run-id "csv-$n" --format json > "$out/$n.verify.json"
 node -e 'let fs=require("fs"),p=process.argv[1],a=JSON.parse(fs.readFileSync(p+".solve.json")).payload.fields,b=JSON.parse(fs.readFileSync(p+".verify.json")).payload.fields;if(a.status!=="Optimal"||b.status!=="Optimal"||a.objective!==process.argv[2]||a.bound!==a.objective||a.evidenceSha256!==b.evidenceSha256||a.cleanupConfirmed!=="true"||b.cleanupConfirmed!=="true")process.exit(1);console.log(JSON.stringify({case:process.argv[3],objective:a.objective,bound:a.bound,elapsedMs:a.elapsedMs,workerPeakBytes:a.workerPeakBytes,replayMs:b.elapsedMs}))' "$out/$n" "$(case "$n" in factory|quoted) echo 151;;12) echo 346;;16) echo 480;;esac)" "$n"
done
test -z "$(find "$WOWDI_UADIE_CGROUP" -maxdepth 1 -name 'wowdi-*' -print)"
