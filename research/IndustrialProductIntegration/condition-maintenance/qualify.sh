#!/bin/bash
set -eu
umask 077
p=$(cd "$(dirname "$0")/../../.." && pwd)
out="$1"; mkdir "$out"
cli="$p/apps/Cli/bin/Release/net10.0/wowdi.dll"
sample="$p/samples/IndustrialScheduling"
timed(){ local n="$1";shift; /usr/bin/time -f 'wallSeconds=%e peakRssKiB=%M' -o "$out/$n.resources" dotnet "$cli" "$@" --format json > "$out/$n.json"; }
for n in condition condition-overdue condition-quiet; do
 timed "$n.solve" study schedule-solve "$sample/$n.json" --evidence "$out/$n.proof.json"
 timed "$n.verify" study schedule-verify "$sample/$n.json" --evidence "$out/$n.proof.json"
 timed "$n.archive" study archive-advanced "$sample/$n.json" --profile schedule --database "$out/evidence.sqlite" --tenant demo --run-id "$n" --evidence "$out/$n.proof.json"
done
cp "$out/evidence.sqlite" "$out/restored.sqlite"
for n in condition condition-overdue condition-quiet; do
 id=$(node -e 'console.log(JSON.parse(JSON.parse(require("fs").readFileSync(process.argv[1])).payload.fields.details).key.evidenceId)' "$out/$n.archive.json")
 timed "$n.replay" study replay-advanced "$sample/$n.json" --profile schedule --database "$out/restored.sqlite" --tenant demo --run-id "$n" --evidence-id "$id"
done
set +e
dotnet "$cli" study schedule-solve "$sample/condition-stale.json" --evidence "$out/stale.proof.json" --format json > "$out/stale.json"
rc=$?
set -e
test "$rc" = 3; test ! -e "$out/stale.proof.json"
set +e
dotnet "$cli" study schedule-verify "$sample/condition-overdue.json" --evidence "$out/condition.proof.json" --format json > "$out/wrong-source.json"
rc=$?
set -e
test "$rc" = 4
node --input-type=module - "$out" <<'JS'
import fs from 'node:fs';
const d=process.argv[2],get=n=>JSON.parse(JSON.parse(fs.readFileSync(d+'/'+n+'.json')).payload.fields.details);
for(const n of ['condition','condition-overdue','condition-quiet']){
 const v=get(n+'.verify'),a=get(n+'.archive'),r=get(n+'.replay'),f=v.conditionForecasts[0];
 const status=n==='condition-overdue'?'ProvenInfeasible':'ProvenOptimal';
 if(v.status!==status||a.key.evidenceId!==r.key.evidenceId||JSON.stringify(v)!==JSON.stringify(r.verdict))throw Error(n);
 if(n==='condition'&&(f.thresholdOffsetSeconds!=='6'||f.maintenanceDeadlineSeconds!==6||f.status!=='MaintenanceRequired'))throw Error('forecast');
 if(n==='condition-overdue'&&f.status!=='Overdue'||n==='condition-quiet'&&f.status!=='NoCrossingWithinDeclaredHorizon')throw Error(n);
 console.log(JSON.stringify({case:n,status,objective:v.objective,bound:v.bound,forecast:f,proofBytes:fs.statSync(d+'/'+n+'.proof.json').size,solve:fs.readFileSync(d+'/'+n+'.solve.resources','utf8').trim(),verify:fs.readFileSync(d+'/'+n+'.verify.resources','utf8').trim(),replay:fs.readFileSync(d+'/'+n+'.replay.resources','utf8').trim()}));
}
JS
