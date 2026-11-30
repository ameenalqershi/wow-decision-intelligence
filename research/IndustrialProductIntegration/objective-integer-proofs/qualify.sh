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
source_for(){ case "$1" in profit|emissions) echo mixed;; finite|soft|infeasible) echo "$1";; esac; }
for n in finite profit emissions soft infeasible;do
 s="$p/samples/IndustrialPlanning/objective-integer-proofs/$(source_for "$n").json"
 goal=min-net-cost;test "$n" != emissions || goal=min-metric:emissions
 dotnet "$cli" study solve "$s" --goal "$goal" --governed --trusted-tenant demo --execution-id "$n" --memory-limit 256 --seconds 30 --evidence "$out/$n.proof.json" --format json > "$out/$n.solve.json"
 dotnet "$cli" study verify "$s" --governed --trusted-tenant demo --execution-id "$n-verify" --memory-limit 256 --seconds 30 --evidence "$out/$n.proof.json" --format json > "$out/$n.verify.json"
 dotnet "$cli" study archive "$s" --tenant demo --run-id "$n" --database "$out/evidence.sqlite" --evidence "$out/$n.proof.json" --format json > "$out/$n.archive.json"
done
cp "$out/evidence.sqlite" "$out/restored.sqlite"
for n in finite profit emissions soft infeasible;do
 s="$p/samples/IndustrialPlanning/objective-integer-proofs/$(source_for "$n").json"
 id=$(node -e 'console.log(JSON.parse(JSON.parse(require("fs").readFileSync(process.argv[1])).payload.fields.details).key.evidenceId)' "$out/$n.archive.json")
 dotnet "$cli" study replay "$s" --tenant demo --run-id "$n" --database "$out/restored.sqlite" --evidence-id "$id" --format json > "$out/$n.replay.json"
done
node --input-type=module - "$out" <<'JS'
import fs from 'node:fs';const d=process.argv[2],get=n=>JSON.parse(JSON.parse(fs.readFileSync(d+'/'+n+'.json')).payload.fields.details);
for(const [n,z] of [['finite','-26'],['profit','-26'],['emissions','4'],['soft','-26'],['infeasible',undefined]]){
 const s=get(n+'.solve'),v=get(n+'.verify'),a=get(n+'.archive'),r=get(n+'.replay');
 const status=z===undefined?'ProvenInfeasible':'ProvenOptimal',kind=n==='finite'?'finite-integer-enumeration':'exact-integer-branch-tree';
 if(s.status!==status||s.result.objective!==z||s.result.lowerBound!==z||s.result.proofKind!==kind||v.result.objective!==z||v.status!==status||!s.cleanupConfirmed||!v.cleanupConfirmed||a.key.evidenceId!==r.key.evidenceId||JSON.stringify(a.verdict)!==JSON.stringify(r.verdict))throw Error(n);
 console.log(JSON.stringify({case:n,status,objective:z,bound:s.result.lowerBound,kind,checked:s.result.checkedAssignments,elapsedMs:s.elapsedMs,verifyMs:v.elapsedMs,workerPeakBytes:s.workerPeakBytes,proofBytes:s.proofBytes}));
}
JS
