#!/bin/bash
set -eu
umask 077
p=$(cd "$(dirname "$0")/../../.." && pwd)
out="$1";mkdir "$out"
cli="$p/apps/Cli/bin/Release/net10.0/wowdi.dll"
for n in factory extended no-outsourcing; do
 /usr/bin/time -f 'wallSeconds=%e peakRssKiB=%M' -o "$out/$n.solve.resources" dotnet "$cli" study joint-solve "$p/samples/IndustrialJoint/$n.json" --evidence "$out/$n.proof.json" --format json > "$out/$n.solve.json"
 /usr/bin/time -f 'wallSeconds=%e peakRssKiB=%M' -o "$out/$n.verify.resources" dotnet "$cli" study joint-verify "$p/samples/IndustrialJoint/$n.json" --evidence "$out/$n.proof.json" --format json > "$out/$n.verify.json"
done
node --input-type=module - "$out" <<'JS'
import fs from 'node:fs';
const d=process.argv[2],get=n=>JSON.parse(JSON.parse(fs.readFileSync(d+'/'+n+'.json')).payload.fields.details);
for(const [n,z] of [['factory','15'],['extended','9'],['no-outsourcing',undefined]]){
 let a=get(n+'.solve'),b=get(n+'.verify');if(a.status!==b.status||a.verdict.objective!==z||b.bound!==z||b.checkedSubsets!==4||b.status!==(z?'ProvenOptimal':'ProvenInfeasible'))throw Error(n);
 console.log(JSON.stringify({case:n,status:b.status,objective:b.objective,bound:b.bound,selectedMask:b.selectedMask,proofBytes:fs.statSync(d+'/'+n+'.proof.json').size,solve:fs.readFileSync(d+'/'+n+'.solve.resources','utf8').trim(),verify:fs.readFileSync(d+'/'+n+'.verify.resources','utf8').trim()}));
}
JS
set +e
dotnet "$cli" study joint-verify "$p/samples/IndustrialJoint/extended.json" --evidence "$out/factory.proof.json" --format json > "$out/stale.json"
rc=$?
set -e
test "$rc" = 4
