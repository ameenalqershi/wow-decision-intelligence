#!/bin/bash
set -eu
umask 077
p=$(cd "$(dirname "$0")/../../.." && pwd)
out="$1";mkdir "$out"
cli="$p/apps/Cli/bin/Release/net10.0/wowdi.dll"
node "$p/research/IndustrialProductIntegration/multi-capacity/generate.mjs" 128 4 8 "$out/baseline.source.json" coupled
node --input-type=module - "$out" <<'JS'
import fs from 'node:fs';const d=process.argv[2],base=JSON.parse(fs.readFileSync(d+'/baseline.source.json'));
for(const [name,id] of [['revised','slow0'],['fallback','slow127']]){
 const m=structuredClone(base);m.revisionId=name;m.planning.activities.find(a=>a.id===id).costs.raw='7';
 fs.writeFileSync(d+'/'+name+'.source.json',JSON.stringify(m));
}
JS
timed(){ local n="$1";shift;/usr/bin/time -f 'wallSeconds=%e peakRssKiB=%M' -o "$out/$n.resources" dotnet "$cli" "$@" --format json > "$out/$n.json"; }
for n in revised fallback;do
 timed "$n.cold" study solve "$out/$n.source.json" --evidence "$out/$n.cold.proof.json"
 timed "$n.memory" study linked-resolve "$out/$n.source.json" --baseline "$out/baseline.source.json" --suffix-groups 120 --evidence "$out/$n.proof.json"
 timed "$n.verify" study verify "$out/$n.source.json" --evidence "$out/$n.proof.json"
 timed "$n.archive" study archive "$out/$n.source.json" --tenant demo --run-id "$n" --database "$out/evidence.sqlite" --evidence "$out/$n.proof.json"
done
cp "$out/evidence.sqlite" "$out/restored.sqlite"
for n in revised fallback;do
 id=$(node -e 'console.log(JSON.parse(JSON.parse(require("fs").readFileSync(process.argv[1])).payload.fields.details).key.evidenceId)' "$out/$n.archive.json")
 timed "$n.replay" study replay "$out/$n.source.json" --tenant demo --run-id "$n" --database "$out/restored.sqlite" --evidence-id "$id"
done
node --input-type=module - "$out" <<'JS'
import fs from 'node:fs';const d=process.argv[2],get=n=>JSON.parse(JSON.parse(fs.readFileSync(d+'/'+n+'.json')).payload.fields.details);
for(const n of ['revised','fallback']){
 const m=get(n+'.memory'),r=m.resolve,c=get(n+'.cold'),v=get(n+'.verify'),a=get(n+'.archive'),b=get(n+'.replay');
 if(r.run.status!=='ProvenOptimal'||JSON.stringify(c.result)!==JSON.stringify(r.run.result)||JSON.stringify(v)!==JSON.stringify(r.run.result)||JSON.stringify(b.verdict)!==JSON.stringify(v)||a.key.evidenceId!==b.key.evidenceId||
 r.reusedTransitions+r.executedTransitions!==m.baseline.executedTransitions||
 (n==='revised'?r.reusedGroups!==120:r.reusedGroups!==0))throw Error(n);
 console.log(JSON.stringify({case:n,objective:v.objective,bound:v.lowerBound,reusedGroups:r.reusedGroups,reusedTransitions:r.reusedTransitions,executedTransitions:r.executedTransitions,verified:v.checkedAssignments,proofBytes:fs.statSync(d+'/'+n+'.proof.json').size,cold:fs.readFileSync(d+'/'+n+'.cold.resources','utf8').trim(),captureAndResolve:fs.readFileSync(d+'/'+n+'.memory.resources','utf8').trim(),verify:fs.readFileSync(d+'/'+n+'.verify.resources','utf8').trim()}));
}
JS
