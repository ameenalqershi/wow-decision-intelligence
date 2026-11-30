#!/bin/bash
set -eu
umask 077
p=$(cd "$(dirname "$0")/../../.." && pwd)
out="$1";mkdir "$out"
cli="$p/apps/Cli/bin/Release/net10.0/wowdi.dll"
node "$p/research/IndustrialProductIntegration/schedule-decomposition/generate.mjs" 64 "$out/base.source.json"
node --input-type=module - "$out" <<'JS'
import fs from 'node:fs';
const d=process.argv[2],m=JSON.parse(fs.readFileSync(d+'/base.source.json'));
m.revisionId='r2';
m.jobs.find(j=>j.id==='b0').alternatives[0].cost=8;
fs.writeFileSync(d+'/revised.source.json',JSON.stringify(m));
JS
timed(){ local n="$1";shift;/usr/bin/time -f 'wallSeconds=%e peakRssKiB=%M' -o "$out/$n.resources" dotnet "$cli" "$@" --format json > "$out/$n.json"; }
timed baseline study schedule-solve "$out/base.source.json" --evidence "$out/base.proof.json"
timed cold study schedule-solve "$out/revised.source.json" --evidence "$out/cold.proof.json"
timed incremental study schedule-solve "$out/revised.source.json" --baseline "$out/base.source.json" --baseline-evidence "$out/base.proof.json" --evidence "$out/revised.proof.json"
timed verify study schedule-verify "$out/revised.source.json" --evidence "$out/revised.proof.json"
timed archive study archive-advanced "$out/revised.source.json" --profile schedule --database "$out/evidence.sqlite" --tenant demo --run-id revised --evidence "$out/revised.proof.json"
cp "$out/evidence.sqlite" "$out/restored.sqlite"
id=$(node -e 'console.log(JSON.parse(JSON.parse(require("fs").readFileSync(process.argv[1])).payload.fields.details).key.evidenceId)' "$out/archive.json")
timed replay study replay-advanced "$out/revised.source.json" --profile schedule --database "$out/restored.sqlite" --tenant demo --run-id revised --evidence-id "$id"
node --input-type=module - "$out" <<'JS'
import fs from 'node:fs';const d=process.argv[2],get=n=>JSON.parse(JSON.parse(fs.readFileSync(d+'/'+n+'.json')).payload.fields.details);
const b=get('baseline'),c=get('cold'),i=get('incremental'),v=get('verify'),a=get('archive'),r=get('replay');
if(b.status!=='ProvenOptimal'||i.status!=='ProvenOptimal'||i.reusedComponents!==63||i.solvedComponents!==1||i.baselineCheckedAssignments!==576||v.checkedAssignments!==576||JSON.stringify(v.objective)!=='[0,325]'||JSON.stringify(c.verdict)!==JSON.stringify(i.verdict)||JSON.stringify(v)!==JSON.stringify(r.verdict)||a.key.evidenceId!==r.key.evidenceId||i.candidateLeaves>=c.candidateLeaves)throw Error('qualification mismatch');
for(const [n,x] of [['baseline',b],['cold',c],['incremental',i]])console.log(JSON.stringify({case:n,status:x.status,objective:x.verdict.objective,candidateLeaves:x.candidateLeaves,reused:x.reusedComponents,solved:x.solvedComponents,baselineChecked:x.baselineCheckedAssignments,checked:x.verdict.checkedAssignments,resources:fs.readFileSync(d+'/'+n+'.resources','utf8').trim()}));
console.log(JSON.stringify({proofBytes:fs.statSync(d+'/revised.proof.json').size,verify:fs.readFileSync(d+'/verify.resources','utf8').trim(),replay:fs.readFileSync(d+'/replay.resources','utf8').trim(),status:r.verdict.status}));
JS
