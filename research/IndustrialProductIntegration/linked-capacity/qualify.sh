#!/bin/bash
set -eu
umask 077
p=$(cd "$(dirname "$0")/../../.." && pwd)
out="$1";mkdir "$out"
cli="$p/apps/Cli/bin/Release/net10.0/wowdi.dll"
sample="$p/samples/IndustrialPlanning/linked-capacity"
export WOWDI_UADIE_ENABLED=true
export WOWDI_UADIE_DOTNET=/usr/bin/dotnet
export WOWDI_UADIE_BOOTSTRAP="$p/src/Runtime.WorkerBootstrap/bin/Release/net10.0/WowDi.Runtime.WorkerBootstrap.dll"
export WOWDI_UADIE_WORKER="$p/apps/Uadie.Worker/bin/Release/net10.0/WowDi.Uadie.Worker.dll"
self="/sys/fs/cgroup$(cut -d: -f3 /proc/self/cgroup)"
test "$(basename "$self")" = supervisor
export WOWDI_UADIE_CGROUP="$(dirname "$self")"
printf '+cpu +memory +pids' > "$WOWDI_UADIE_CGROUP/cgroup.subtree_control"
node "$p/research/IndustrialProductIntegration/linked-capacity/generate.mjs" 256 128 1 "$out/medium.source.json"
node "$p/research/IndustrialProductIntegration/linked-capacity/generate.mjs" 1024 512 1 "$out/large.source.json"
source_for(){ case "$1" in medium|large) echo "$out/$1.source.json";; *) echo "$sample/$1.json";; esac; }
for n in linked direct infeasible medium large; do
 s=$(source_for "$n")
 dotnet "$cli" study solve "$s" --governed --trusted-tenant demo --execution-id "$n" --memory-limit 256 --seconds 30 --evidence "$out/$n.proof.json" --format json > "$out/$n.solve.json"
 dotnet "$cli" study verify "$s" --governed --trusted-tenant demo --execution-id "$n-verify" --memory-limit 256 --seconds 30 --evidence "$out/$n.proof.json" --format json > "$out/$n.verify.json"
 dotnet "$cli" study archive "$s" --tenant demo --run-id "$n" --database "$out/evidence.sqlite" --evidence "$out/$n.proof.json" --format json > "$out/$n.archive.json"
done
cp "$out/evidence.sqlite" "$out/restored.sqlite"
for n in linked direct infeasible medium large; do
 s=$(source_for "$n")
 id=$(node -e 'console.log(JSON.parse(JSON.parse(require("fs").readFileSync(process.argv[1])).payload.fields.details).key.evidenceId)' "$out/$n.archive.json")
 dotnet "$cli" study replay "$s" --tenant demo --run-id "$n" --database "$out/restored.sqlite" --evidence-id "$id" --format json > "$out/$n.replay.json"
done
node --input-type=module - "$out" <<'JS'
import fs from 'node:fs';const d=process.argv[2],get=n=>JSON.parse(JSON.parse(fs.readFileSync(d+'/'+n+'.json')).payload.fields.details);
for(const [n,z] of [['linked','11'],['direct','11'],['infeasible',undefined],['medium','768'],['large','3072']]){
 const s=get(n+'.solve'),v=get(n+'.verify'),a=get(n+'.archive'),r=get(n+'.replay');
 const status=z===undefined?'ProvenInfeasible':'ProvenOptimal';
 if(s.status!==status||s.result.objective!==z||s.result.lowerBound!==z||v.result.objective!==z||v.status!==status||r.verdict.objective!==z||a.key.evidenceId!==r.key.evidenceId||JSON.stringify(a.verdict)!==JSON.stringify(r.verdict)||!s.cleanupConfirmed||!v.cleanupConfirmed)throw Error(n);
 console.log(JSON.stringify({case:n,status:s.status,objective:s.result.objective,bound:s.result.lowerBound,proofKind:s.result.proofKind,checked:s.result.checkedAssignments,elapsedMs:s.elapsedMs,verifyMs:v.elapsedMs,workerPeakBytes:s.workerPeakBytes,proofBytes:s.proofBytes,workersStarted:s.workersStarted}));
}
JS
