#!/bin/bash
set -eu
umask 077
p=$(cd "$(dirname "$0")/../../.." && pwd)
out="$1"; mkdir "$out"
cli="$p/apps/Cli/bin/Release/net10.0/wowdi.dll"
sample="$p/samples/IndustrialPlanning/integer-proof"
export WOWDI_UADIE_ENABLED=true
export WOWDI_UADIE_DOTNET=/usr/bin/dotnet
export WOWDI_UADIE_BOOTSTRAP="$p/src/Runtime.WorkerBootstrap/bin/Release/net10.0/WowDi.Runtime.WorkerBootstrap.dll"
export WOWDI_UADIE_WORKER="$p/apps/Uadie.Worker/bin/Release/net10.0/WowDi.Uadie.Worker.dll"
self="/sys/fs/cgroup$(cut -d: -f3 /proc/self/cgroup)"
test "$(basename "$self")" = supervisor
export WOWDI_UADIE_CGROUP="$(dirname "$self")"
printf '+cpu +memory +pids' > "$WOWDI_UADIE_CGROUP/cgroup.subtree_control"
run(){ dotnet "$cli" "$@" --format json; }
for n in mixed integer infeasible; do
 run study solve "$sample/$n.json" --evidence "$out/$n.proof.json" --governed --trusted-tenant demo --execution-id "$n" --memory-limit 256 --seconds 30 > "$out/$n.solve.json"
 run study verify "$sample/$n.json" --evidence "$out/$n.proof.json" --governed --trusted-tenant demo --execution-id "$n-replay" --memory-limit 256 --seconds 30 > "$out/$n.verify.json"
 run study archive "$sample/$n.json" --evidence "$out/$n.proof.json" --database "$out/evidence.sqlite" --tenant demo --run-id "$n" > "$out/$n.archive.json"
 id=$(node -e 'let x=JSON.parse(JSON.parse(require("fs").readFileSync(process.argv[1])).payload.fields.details);console.log(x.key.evidenceId)' "$out/$n.archive.json")
 run study replay "$sample/$n.json" --database "$out/evidence.sqlite" --tenant demo --run-id "$n" --evidence-id "$id" > "$out/$n.replay.json"
done
node --input-type=module - "$out" <<'JS'
import fs from 'node:fs';
const d=process.argv[2],read=n=>JSON.parse(JSON.parse(fs.readFileSync(d+'/'+n+'.json')).payload.fields.details);
for(const n of ['mixed','integer','infeasible']){
 let s=read(n+'.solve'),v=read(n+'.verify'),a=read(n+'.archive'),r=read(n+'.replay');
 let status=n==='infeasible'?'ProvenInfeasible':'ProvenOptimal';
 if(s.status!==status||v.status!==status||r.verdict.status!==status||a.key.evidenceId!==r.key.evidenceId||s.result.proofKind!=='exact-integer-branch-tree'||s.result.checkedAssignments!==3||s.saved!==true||s.cleanupConfirmed!==true||v.cleanupConfirmed!==true||n!=='infeasible'&&(s.result.objective!=='4'||s.result.lowerBound!=='4'))throw Error(n);
 console.log(JSON.stringify({case:n,status,objective:s.result.objective,bound:s.result.lowerBound,nodes:s.result.checkedAssignments,solveMs:s.elapsedMs,replayMs:v.elapsedMs,peak:s.workerPeakBytes,proofBytes:s.proofBytes,archived:true}));
}
JS
test -z "$(find "$WOWDI_UADIE_CGROUP" -maxdepth 1 -name 'wowdi-*' -print)"
