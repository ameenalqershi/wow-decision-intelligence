#!/bin/bash
set -eu
umask 077
p=$(cd "$(dirname "$0")/../../.." && pwd)
out="$1"; mkdir "$out"
cli="$p/apps/Cli/bin/Release/net10.0/wowdi.dll"
run(){ dotnet "$cli" "$@" --format json; }
timed(){ local name="$1"; shift; /usr/bin/time -f 'wallSeconds=%e peakRssKiB=%M' -o "$out/$name.resources" dotnet "$cli" "$@" --format json > "$out/$name.json"; }
sample="$p/samples/IndustrialScheduling"
for n in factory preventive maintenance-infeasible; do
 timed "$n.solve" study schedule-solve "$sample/$n.json" --evidence "$out/$n.proof.json"
 timed "$n.verify" study schedule-verify "$sample/$n.json" --evidence "$out/$n.proof.json"
done
set +e
run study schedule-verify "$sample/maintenance-infeasible.json" --evidence "$out/preventive.proof.json" > "$out/wrong-source.json"
rc=$?
set -e
test "$rc" = 4
base="$p/samples/IndustrialPlanning/factory.json"
for n in new-line machine-down combined-outage; do
 run study scenario "$base" --changes "$p/samples/IndustrialPlanning/scenarios/$n.json" --output "$out/$n.study.json" > "$out/$n.scenario.json"
 timed "$n.solve" study solve "$out/$n.study.json" --evidence "$out/$n.proof.json"
 timed "$n.verify" study verify "$out/$n.study.json" --evidence "$out/$n.proof.json"
done
node --input-type=module - "$out" "$base" "$p" <<'JS'
import fs from 'node:fs';import crypto from 'node:crypto';
const [out,base,p]=process.argv.slice(2),hash=crypto.createHash('sha256').update(fs.readFileSync(base)).digest('hex');
const read=f=>JSON.parse(fs.readFileSync(f));
const item=(n,probability)=>({probability,patch:read(p+'/samples/IndustrialPlanning/scenarios/'+n+'.json'),evidence:read(out+'/'+n+'.proof.json')});
for(const [name,scenarios] of [['risk',[item('new-line','3/4'),item('machine-down','1/4')]],['risk-infeasible',[item('new-line','9/10'),item('combined-outage','1/10')]]]){
 fs.writeFileSync(out+'/'+name+'.manifest.json',JSON.stringify({schema:'wowdi.industrial-risk/1',baseSha256:hash,confidence:'3/4',scenarios}));
}
JS
for n in risk risk-infeasible; do timed "$n" study risk "$base" --changes "$out/$n.manifest.json"; done
node --input-type=module - "$out" <<'JS'
import fs from 'node:fs';
const d=process.argv[2],detail=n=>JSON.parse(JSON.parse(fs.readFileSync(d+'/'+n+'.json')).payload.fields.details);
for(const n of ['factory','preventive','maintenance-infeasible']){
 let a=detail(n+'.solve'),b=detail(n+'.verify');
 if(a.status!==b.status||JSON.stringify(a.verdict.objective)!==JSON.stringify(b.objective)||a.status!==(n==='maintenance-infeasible'?'ProvenInfeasible':'ProvenOptimal'))throw Error(n);
 console.log(JSON.stringify({case:n,status:b.status,objective:b.objective,assignments:b.checkedAssignments,proofBytes:fs.statSync(d+'/'+n+'.proof.json').size,solve:fs.readFileSync(d+'/'+n+'.solve.resources','utf8').trim(),verify:fs.readFileSync(d+'/'+n+'.verify.resources','utf8').trim()}));
}
const a=detail('risk'),b=detail('risk-infeasible');
if(a.expectedCost.lower!=='32923/40'||a.expectedCost.upper!==a.expectedCost.lower||b.infeasibleProbability!=='1/10')throw Error('risk results');
console.log(JSON.stringify({case:'risk',expected:a.expectedCost,worst:a.worstCost,tail:a.conditionalTailCost,infeasibleProbability:b.infeasibleProbability}));
JS
