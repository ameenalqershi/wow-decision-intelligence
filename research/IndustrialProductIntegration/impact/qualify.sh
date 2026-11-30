#!/bin/bash
set -eu
umask 077
p=$(cd "$(dirname "$0")/../../.." && pwd)
out="$1"; mkdir "$out"
cli="$p/apps/Cli/bin/Release/net10.0/wowdi.dll"
export WOWDI_UADIE_ENABLED=true
export WOWDI_UADIE_DOTNET=/usr/bin/dotnet
export WOWDI_UADIE_BOOTSTRAP="$p/src/Runtime.WorkerBootstrap/bin/Release/net10.0/WowDi.Runtime.WorkerBootstrap.dll"
export WOWDI_UADIE_WORKER="$p/apps/Uadie.Worker/bin/Release/net10.0/WowDi.Uadie.Worker.dll"
self="/sys/fs/cgroup$(cut -d: -f3 /proc/self/cgroup)"
test "$(basename "$self")" = supervisor
export WOWDI_UADIE_CGROUP="$(dirname "$self")"
printf '+cpu +memory +pids' > "$WOWDI_UADIE_CGROUP/cgroup.subtree_control"
for n in cost profit emissions quality impossible; do
 case "$n" in cost|impossible) goal=min-cost;; profit) goal=min-net-cost;; emissions) goal=min-metric:emissions;; quality) goal=min-metric:quality-loss;; esac
 s="$p/samples/IndustrialPlanning/impact/factory.json"
 test "$n" != impossible || s="$p/samples/IndustrialPlanning/impact/impossible.json"
 dotnet "$cli" study solve "$s" --goal "$goal" --governed --trusted-tenant demo --execution-id "$n" --evidence "$out/$n.proof.json" --format json > "$out/$n.solve.json"
 dotnet "$cli" study verify "$s" --governed --trusted-tenant demo --execution-id "$n-verify" --evidence "$out/$n.proof.json" --format json > "$out/$n.verify.json"
 dotnet "$cli" study archive "$s" --tenant demo --run-id "$n" --database "$out/evidence.sqlite" --evidence "$out/$n.proof.json" --format json > "$out/$n.archive.json"
 id=$(node -e 'console.log(JSON.parse(JSON.parse(require("fs").readFileSync(process.argv[1])).payload.fields.details).key.evidenceId)' "$out/$n.archive.json")
 dotnet "$cli" study replay "$s" --tenant demo --run-id "$n" --database "$out/evidence.sqlite" --evidence-id "$id" --format json > "$out/$n.replay.json"
done
node --input-type=module - "$out" <<'JS'
import fs from 'node:fs';
const d=process.argv[2],get=n=>JSON.parse(JSON.parse(fs.readFileSync(d+'/'+n+'.json')).payload.fields.details);
for(const [n,z] of [['cost','38'],['profit','-42'],['emissions','10'],['quality','0'],['impossible',undefined]]){
 const s=get(n+'.solve'),v=get(n+'.verify'),a=get(n+'.archive'),r=get(n+'.replay');
 const status=z===undefined?'ProvenInfeasible':'ProvenOptimal';
 if(s.status!==status||s.result.objective!==z||s.result.lowerBound!==z||v.result.objective!==z||r.verdict.objective!==z||a.key.evidenceId!==r.key.evidenceId||!s.cleanupConfirmed||!v.cleanupConfirmed)throw Error(n);
 console.log(JSON.stringify({case:n,status:s.status,...s.result,elapsedMs:s.elapsedMs,peak:s.workerPeakBytes,proofBytes:s.proofBytes}));
}
JS
