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
node "$p/research/IndustrialProductIntegration/multi-capacity/generate.mjs" 128 4 8 "$out/reference.source.json" coupled
node --input-type=module - "$out" <<'JS'
import fs from 'node:fs';const d=process.argv[2],m=JSON.parse(fs.readFileSync(d+'/reference.source.json'));
m.revisionId="scaled";delete m.planning.linkedCapacityProof;delete m.planning.reduceLinkedCapacity;
const factors=[100000,200000,300000,400000];
for(const c of m.planning.capacities){const f=factors[Number(c.resource.at(-1))];c.limit=String(8*f+f-1);}
for(const a of m.planning.activities)for(const u of a.uses??[])u.amount=String(Number(u.amount)*factors[Number(u.resource.at(-1))]);
fs.writeFileSync(d+'/scaled.source.json',JSON.stringify(m));
m.revisionId='unreduced';m.planning.linkedCapacityProof=false;
fs.writeFileSync(d+'/unreduced.source.json',JSON.stringify(m));
JS
for n in reference scaled;do
 s="$out/$n.source.json"
 dotnet "$cli" study solve "$s" --governed --trusted-tenant demo --execution-id "$n" --memory-limit 256 --seconds 30 --evidence "$out/$n.proof.json" --format json > "$out/$n.solve.json"
 dotnet "$cli" study verify "$s" --governed --trusted-tenant demo --execution-id "$n-verify" --memory-limit 256 --seconds 30 --evidence "$out/$n.proof.json" --format json > "$out/$n.verify.json"
 dotnet "$cli" study archive "$s" --tenant demo --run-id "$n" --database "$out/evidence.sqlite" --evidence "$out/$n.proof.json" --format json > "$out/$n.archive.json"
done
cp "$out/evidence.sqlite" "$out/restored.sqlite"
for n in reference scaled;do
 id=$(node -e 'console.log(JSON.parse(JSON.parse(require("fs").readFileSync(process.argv[1])).payload.fields.details).key.evidenceId)' "$out/$n.archive.json")
 dotnet "$cli" study replay "$out/$n.source.json" --tenant demo --run-id "$n" --database "$out/restored.sqlite" --evidence-id "$id" --format json > "$out/$n.replay.json"
done
dotnet "$cli" study solve "$out/unreduced.source.json" --governed --trusted-tenant demo --execution-id opt-out --memory-limit 256 --seconds 30 --evidence "$out/unreduced.proof.json" --format json > "$out/unreduced.json"
node --input-type=module - "$out" <<'JS'
import fs from 'node:fs';const d=process.argv[2],get=n=>JSON.parse(JSON.parse(fs.readFileSync(d+'/'+n+'.json')).payload.fields.details);
for(const n of ['reference','scaled']){
 const s=get(n+'.solve'),v=get(n+'.verify'),a=get(n+'.archive'),r=get(n+'.replay');
 if(s.status!=='ProvenOptimal'||s.result.objective!=='576'||s.result.lowerBound!=='576'||v.result.objective!=='576'||s.result.checkedAssignments!==111248||!s.cleanupConfirmed||!v.cleanupConfirmed||a.key.evidenceId!==r.key.evidenceId||JSON.stringify(a.verdict)!==JSON.stringify(r.verdict))throw Error(n);
 console.log(JSON.stringify({case:n,objective:s.result.objective,bound:s.result.lowerBound,checked:s.result.checkedAssignments,elapsedMs:s.elapsedMs,verifyMs:v.elapsedMs,workerPeakBytes:s.workerPeakBytes,proofBytes:s.proofBytes,resources:s.result.resourceUse}));
}
if(get("unreduced").method==="exact-linked-capacity-dp")throw Error("opt-out");
const source=JSON.parse(fs.readFileSync(d+'/scaled.source.json'));
console.log(JSON.stringify({originalCapacities:source.planning.capacities.map(c=>c.limit),unreducedStates:source.planning.capacities.reduce((a,c)=>a*(BigInt(c.limit)+1n),1n).toString(),reducedStates:6561,optOutMethod:get("unreduced").method}));
JS
