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
node "$p/research/IndustrialProductIntegration/fixed-column-reduction/generate.mjs" 2000 "$out/scale.source.json"
source_for(){ case "$1" in scale) echo "$out/scale.source.json";; mixed) echo "$p/samples/IndustrialPlanning/fixed-column-reduction/mixed.json";; infeasible) echo "$p/samples/IndustrialPlanning/fixed-column-reduction/infeasible.json";; esac; }
for n in mixed infeasible scale;do
 s=$(source_for "$n")
 goal=min-net-cost;test "$n" != scale || goal=min-cost
 dotnet "$cli" study solve "$s" --goal "$goal" --governed --trusted-tenant demo --execution-id "$n" --memory-limit 256 --seconds 30 --evidence "$out/$n.proof.json" --format json > "$out/$n.solve.json"
 dotnet "$cli" study verify "$s" --governed --trusted-tenant demo --execution-id "$n-verify" --memory-limit 256 --seconds 30 --evidence "$out/$n.proof.json" --format json > "$out/$n.verify.json"
 dotnet "$cli" study solve "$s" --goal "$goal" --evidence "$out/$n.local.proof.json" --format json > "$out/$n.local.json"
 dotnet "$cli" study archive "$s" --tenant demo --run-id "$n" --database "$out/evidence.sqlite" --evidence "$out/$n.proof.json" --format json > "$out/$n.archive.json"
done
cp "$out/evidence.sqlite" "$out/restored.sqlite"
for n in mixed infeasible scale;do
 s=$(source_for "$n")
 id=$(node -e 'console.log(JSON.parse(JSON.parse(require("fs").readFileSync(process.argv[1])).payload.fields.details).key.evidenceId)' "$out/$n.archive.json")
 dotnet "$cli" study replay "$s" --tenant demo --run-id "$n" --database "$out/restored.sqlite" --evidence-id "$id" --format json > "$out/$n.replay.json"
done
node --input-type=module - "$out" <<'JS'
import fs from 'node:fs';const d=process.argv[2],get=n=>JSON.parse(JSON.parse(fs.readFileSync(d+'/'+n+'.json')).payload.fields.details);
for(const [n,z,before,after] of [['mixed','-42',3,2],['infeasible',undefined,1,0],['scale','2001',2001,1]]){
 const s=get(n+'.solve'),v=get(n+'.verify'),l=get(n+'.local'),a=get(n+'.archive'),r=get(n+'.replay');
 const status=z===undefined?'ProvenInfeasible':'ProvenOptimal';
 if(s.status!==status||s.result.objective!==z||s.result.lowerBound!==z||v.result.objective!==z||v.status!==status||l.reduction.originalVariables!==before||l.reduction.reducedVariables!==after||!s.cleanupConfirmed||!v.cleanupConfirmed||a.key.evidenceId!==r.key.evidenceId||JSON.stringify(a.verdict)!==JSON.stringify(r.verdict)||JSON.stringify(l.result)!==JSON.stringify(s.result))throw Error(n);
 console.log(JSON.stringify({case:n,status,objective:z,bound:s.result.lowerBound,method:s.method,reduction:l.reduction,elapsedMs:s.elapsedMs,verifyMs:v.elapsedMs,workerPeakBytes:s.workerPeakBytes,proofBytes:s.proofBytes}));
}
JS
