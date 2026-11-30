#!/bin/bash
set -eu
umask 077
p=$(cd "$(dirname "$0")/../../.." && pwd)
out="$1";mkdir "$out"
cli="$p/apps/Cli/bin/Release/net10.0/wowdi.dll"
export WOWDI_UADIE_ENABLED=true WOWDI_UADIE_DOTNET=/usr/bin/dotnet
export WOWDI_UADIE_BOOTSTRAP="$p/src/Runtime.WorkerBootstrap/bin/Release/net10.0/WowDi.Runtime.WorkerBootstrap.dll"
export WOWDI_UADIE_WORKER="$p/apps/Uadie.Worker/bin/Release/net10.0/WowDi.Uadie.Worker.dll"
self="/sys/fs/cgroup$(cut -d: -f3 /proc/self/cgroup)"
test "$(basename "$self")" = supervisor
export WOWDI_UADIE_CGROUP="$(dirname "$self")"
printf '+cpu +memory +pids' > "$WOWDI_UADIE_CGROUP/cgroup.subtree_control"
for k in 2 4;do
 if test "$k" = 2;then cap=32;else cap=8;fi
 s="$out/$k.source.json"
 node "$p/research/IndustrialProductIntegration/multi-capacity/generate.mjs" 128 "$k" "$cap" "$s" coupled
 dotnet "$cli" study solve "$s" --governed --trusted-tenant demo --execution-id "coupled-$k" --memory-limit 256 --seconds 30 --evidence "$out/$k.proof.json" --format json > "$out/$k.solve.json"
 dotnet "$cli" study verify "$s" --governed --trusted-tenant demo --execution-id "verify-$k" --memory-limit 256 --seconds 30 --evidence "$out/$k.proof.json" --format json > "$out/$k.verify.json"
done
node --input-type=module - "$out" <<'JS'
import fs from 'node:fs';const d=process.argv[2],get=n=>JSON.parse(JSON.parse(fs.readFileSync(d+'/'+n+'.json')).payload.fields.details);
for(const [k,z] of [[2,'512'],[4,'576']]){
 const s=get(k+'.solve'),v=get(k+'.verify');
 if(s.status!=='ProvenOptimal'||s.result.objective!==z||s.result.lowerBound!==z||v.result.objective!==z||!s.cleanupConfirmed||!v.cleanupConfirmed)throw Error(k);
 console.log(JSON.stringify({resources:k,orders:128,binaryVariables:256,objective:z,bound:s.result.lowerBound,checked:s.result.checkedAssignments,elapsedMs:s.elapsedMs,verifyMs:v.elapsedMs,workerPeakBytes:s.workerPeakBytes,proofBytes:s.proofBytes}));
}
JS
