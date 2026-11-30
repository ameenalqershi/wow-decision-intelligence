#!/bin/bash
set -eu
umask 077
p=$(cd "$(dirname "$0")/../../.." && pwd)
d="$p/research/IndustrialProductIntegration/source-input"
export WOWDI_UADIE_ENABLED=true
export WOWDI_UADIE_DOTNET=/usr/bin/dotnet
export WOWDI_UADIE_BOOTSTRAP="$p/src/Runtime.WorkerBootstrap/bin/Release/net10.0/WowDi.Runtime.WorkerBootstrap.dll"
export WOWDI_UADIE_WORKER="$p/apps/Uadie.Worker/bin/Release/net10.0/WowDi.Uadie.Worker.dll"
self="/sys/fs/cgroup$(cut -d: -f3 /proc/self/cgroup)"
test "$(basename "$self")" = supervisor
export WOWDI_UADIE_CGROUP="$(dirname "$self")"
printf '+cpu +memory +pids' > "$WOWDI_UADIE_CGROUP/cgroup.subtree_control"
cli="$p/apps/Cli/bin/Release/net10.0/wowdi.dll"
h="$p/research/IndustrialProductIntegration/harness/bin/Release/net10.0/IntegrationHarness.dll"
out="$1"; mkdir "$out"
for n in factory revised; do
 dotnet "$h" import-source "$d/$n.json" "$out/$n.udir.json" > "$out/$n.import.json"
 dotnet "$cli" solve "$out/$n.udir.json" --solver uadie-factory --evidence "$out/$n.evidence.json" --run-id "$n" --time-limit 30 --memory-limit 256 --format json > "$out/$n.solve.json"
 dotnet "$h" verify-source "$d/$n.json" "$out/$n.udir.json" > "$out/$n.mapping.json"
 dotnet "$cli" decision verify "$out/$n.udir.json" --evidence "$out/$n.evidence.json" --run-id "$n" --format json > "$out/$n.replay.json"
 node -e 'let fs=require("fs"),p=process.argv[1],a=JSON.parse(fs.readFileSync(p+".solve.json")).payload.fields,b=JSON.parse(fs.readFileSync(p+".replay.json")).payload.fields;if(a.status!=="Optimal"||b.status!=="Optimal"||a.objective!==process.argv[2]||a.bound!==a.objective||a.evidenceSha256!==b.evidenceSha256||a.cleanupConfirmed!=="true"||b.cleanupConfirmed!=="true")process.exit(1);console.log(JSON.stringify({objective:a.objective,bound:a.bound,elapsedMs:a.elapsedMs,workerPeakBytes:a.workerPeakBytes,replayMs:b.elapsedMs}))' "$out/$n" "$(if [ "$n" = factory ]; then echo 151; else echo 167; fi)"
done
test -z "$(find "$WOWDI_UADIE_CGROUP" -maxdepth 1 -name 'wowdi-*' -print)"
