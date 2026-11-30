#!/bin/bash
set -eu
umask 077
p=$(cd "$(dirname "$0")/../../.." && pwd)
out="$1";mkdir "$out"
cli="$p/apps/Cli/bin/Release/net10.0/wowdi.dll"
node "$p/research/IndustrialProductIntegration/multi-capacity/generate.mjs" 128 4 8 "$out/baseline.source.json" coupled
node --input-type=module - "$out" <<'JS'
import fs from 'node:fs';const d=process.argv[2],base=JSON.parse(fs.readFileSync(d+'/baseline.source.json'));
for(const [name,id] of [['revised','slow127'],['fallback','slow0']]){
 const m=structuredClone(base);m.revisionId=name;m.planning.activities.find(a=>a.id===id).costs.raw='7';
 fs.writeFileSync(d+'/'+name+'.source.json',JSON.stringify(m));
}
JS
timed(){ local n="$1";shift;/usr/bin/time -f 'wallSeconds=%e peakRssKiB=%M' -o "$out/$n.resources" dotnet "$cli" "$@" --format json > "$out/$n.json"; }
for n in baseline revised fallback;do
 timed "$n.solve" study solve "$out/$n.source.json" --evidence "$out/$n.proof.json"
done
for n in revised fallback;do
 timed "$n.cold" study verify "$out/$n.source.json" --evidence "$out/$n.proof.json"
 timed "$n.memory" study linked-replay "$out/$n.source.json" --evidence "$out/$n.proof.json" --baseline "$out/baseline.source.json" --baseline-evidence "$out/baseline.proof.json" --prefix-groups 120
done
node --input-type=module - "$out" <<'JS'
import fs from 'node:fs';const d=process.argv[2],get=n=>JSON.parse(JSON.parse(fs.readFileSync(d+'/'+n+'.json')).payload.fields.details);
for(const n of ['revised','fallback']){
 const m=get(n+'.memory'),r=m.replay,c=get(n+'.cold');
 const v=c.verdict??c.result??c;
 if(r.verdict.status!=='ProvenOptimal'||JSON.stringify(v)!==JSON.stringify(r.verdict)||r.executedTransitions+r.reusedTransitions!==r.verdict.checkedAssignments||
   (n==='revised'?(r.reusedGroups!==120||r.reusedTransitions<=r.executedTransitions):(r.reusedGroups!==0||r.reusedTransitions!==0)))throw Error(n+': '+JSON.stringify({c,m}));
 console.log(JSON.stringify({case:n,objective:r.verdict.objective,bound:r.verdict.lowerBound,baselineChecked:m.baselineCheckedAssignments,groups:r.reusedGroups,reused:r.reusedTransitions,executed:r.executedTransitions,total:r.verdict.checkedAssignments,cold:fs.readFileSync(d+'/'+n+'.cold.resources','utf8').trim(),memory:fs.readFileSync(d+'/'+n+'.memory.resources','utf8').trim()}));
}
JS
