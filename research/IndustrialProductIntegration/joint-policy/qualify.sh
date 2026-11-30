#!/bin/bash
set -eu
umask 077
p=$(cd "$(dirname "$0")/../../.." && pwd)
out="$1";mkdir "$out"
cli="$p/apps/Cli/bin/Release/net10.0/wowdi.dll"
for n in policy policy-worst policy-infeasible; do
 /usr/bin/time -f 'wallSeconds=%e peakRssKiB=%M' -o "$out/$n.solve.resources" dotnet "$cli" study policy-solve "$p/samples/IndustrialJoint/$n.json" --evidence "$out/$n.proof.json" --format json > "$out/$n.solve.json"
 /usr/bin/time -f 'wallSeconds=%e peakRssKiB=%M' -o "$out/$n.verify.resources" dotnet "$cli" study policy-verify "$p/samples/IndustrialJoint/$n.json" --evidence "$out/$n.proof.json" --format json > "$out/$n.verify.json"
done
node --input-type=module - "$out" <<'JS'
import fs from 'node:fs';
const d=process.argv[2],get=n=>JSON.parse(JSON.parse(fs.readFileSync(d+'/'+n+'.json')).payload.fields.details);
for(const n of ['policy','policy-worst','policy-infeasible']){
 const a=get(n+'.solve'),b=get(n+'.verify');
 if(a.status!==b.status||b.checkedMasks!==4)throw Error(n);
 if(n==='policy-infeasible'){if(b.status!=='ProvenInfeasible'||b.perfectInformationCost!=='5')throw Error(n);}
 else if(b.status!=='ProvenOptimal'||b.objective!=='15'||b.bound!=='15'||b.perfectInformationCost!=='12'||b.informationValue!=='3'||!b.recourse.every(x=>x.decision.selectedMask===b.sharedMask))throw Error(n);
 console.log(JSON.stringify({case:n,status:b.status,objective:b.objective,bound:b.bound,expected:b.expectedCost,worst:b.worstCost,perfect:b.perfectInformationCost,information:b.informationValue,proofBytes:fs.statSync(d+'/'+n+'.proof.json').size,solve:fs.readFileSync(d+'/'+n+'.solve.resources','utf8').trim(),verify:fs.readFileSync(d+'/'+n+'.verify.resources','utf8').trim()}));
}
JS
set +e
dotnet "$cli" study policy-verify "$p/samples/IndustrialJoint/policy-worst.json" --evidence "$out/policy.proof.json" --format json > "$out/stale.json"
rc=$?
set -e
test "$rc" = 4
