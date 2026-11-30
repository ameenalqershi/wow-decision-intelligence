#!/bin/bash
set -eu
umask 077
p=$(cd "$(dirname "$0")/../../.." && pwd)
out="$1";mkdir "$out"
cli="$p/apps/Cli/bin/Release/net10.0/wowdi.dll"
node "$p/research/IndustrialProductIntegration/multi-capacity/generate.mjs" 128 4 8 "$out/baseline.source.json" coupled
node --input-type=module - "$out" <<'JS'
import fs from 'node:fs';const d=process.argv[2],base=JSON.parse(fs.readFileSync(d+'/baseline.source.json'));
const m=structuredClone(base);m.revisionId='revised';m.planning.activities.find(a=>a.id==='slow0').costs.raw='7';
fs.writeFileSync(d+'/revised.source.json',JSON.stringify(m));
JS
timed(){ local n="$1";shift;/usr/bin/time -f 'wallSeconds=%e peakRssKiB=%M' -o "$out/$n.resources" dotnet "$cli" "$@" --format json > "$out/$n.json"; }
timed capture study linked-cache-save "$out/baseline.source.json" --suffix-groups 120 --checkpoint "$out/checkpoint.json"
cp "$out/checkpoint.json" "$out/restored.checkpoint.json"
node --input-type=module - "$out" <<'JS'
import fs from 'node:fs';const d=process.argv[2],m=JSON.parse(fs.readFileSync(d+'/checkpoint.json'));m.tail=m.tail.map(()=>null);fs.writeFileSync(d+'/tampered.checkpoint.json',JSON.stringify(m));
JS
timed cold study solve "$out/revised.source.json" --evidence "$out/cold.proof.json"
for n in restored tampered;do
 timed "$n.solve" study linked-cache-solve "$out/revised.source.json" --checkpoint "$out/$n.checkpoint.json" --evidence "$out/$n.proof.json"
 timed "$n.verify" study verify "$out/revised.source.json" --evidence "$out/$n.proof.json"
done
timed archive study archive "$out/revised.source.json" --tenant demo --run-id restored --database "$out/evidence.sqlite" --evidence "$out/restored.proof.json"
cp "$out/evidence.sqlite" "$out/restored.sqlite"
id=$(node -e 'console.log(JSON.parse(JSON.parse(require("fs").readFileSync(process.argv[1])).payload.fields.details).key.evidenceId)' "$out/archive.json")
timed replay study replay "$out/revised.source.json" --tenant demo --run-id restored --database "$out/restored.sqlite" --evidence-id "$id"
node --input-type=module - "$out" <<'JS'
import fs from 'node:fs';const d=process.argv[2],get=n=>JSON.parse(JSON.parse(fs.readFileSync(d+'/'+n+'.json')).payload.fields.details);
const c=get('cold'),a=get('archive'),b=get('replay');
for(const n of ['restored','tampered']){
 const s=get(n+'.solve'),v=get(n+'.verify'),r=s.resolve;
 if(r.run.status!=='ProvenOptimal'||v.objective!=='576'||v.lowerBound!=='576'||JSON.stringify(v)!==JSON.stringify(c.result)||JSON.stringify(v)!==JSON.stringify(r.run.result)||
 (n==='restored'?(s.cacheStatus!=='ReusedAndIndependentlyVerified'||r.reusedGroups!==120):(s.cacheStatus!=='CandidateRejected'||r.reusedGroups!==0)))throw Error(n);
 console.log(JSON.stringify({case:n,cacheStatus:s.cacheStatus,objective:v.objective,bound:v.lowerBound,reusedGroups:r.reusedGroups,reusedTransitions:r.reusedTransitions,executedTransitions:r.executedTransitions,verifyTransitions:v.checkedAssignments,checkpointBytes:fs.statSync(d+'/'+n+'.checkpoint.json').size,proofBytes:fs.statSync(d+'/'+n+'.proof.json').size,solve:fs.readFileSync(d+'/'+n+'.solve.resources','utf8').trim(),verify:fs.readFileSync(d+'/'+n+'.verify.resources','utf8').trim()}));
}
if(JSON.stringify(b.verdict)!==JSON.stringify(c.result)||a.key.evidenceId!==b.key.evidenceId)throw Error('archive mismatch');
console.log(JSON.stringify({cold:fs.readFileSync(d+'/cold.resources','utf8').trim(),capture:fs.readFileSync(d+'/capture.resources','utf8').trim()}));
JS
