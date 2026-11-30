#!/bin/bash
set -eu
umask 077
p=$(cd "$(dirname "$0")/../../.." && pwd)
out="$1";mkdir "$out"
cli="$p/apps/Cli/bin/Release/net10.0/wowdi.dll"
timed(){ local n="$1";shift;/usr/bin/time -f 'wallSeconds=%e peakRssKiB=%M' -o "$out/$n.resources" dotnet "$cli" "$@" --format json > "$out/$n.json"; }
for n in factory insufficient soft; do
 s="$p/samples/IndustrialPlanning/multi-lot/$n.json"
 timed "$n.solve" study solve "$s" --evidence "$out/$n.proof.json"
 timed "$n.verify" study verify "$s" --evidence "$out/$n.proof.json"
 timed "$n.report" study report "$s" --evidence "$out/$n.proof.json"
 timed "$n.archive" study archive "$s" --database "$out/evidence.sqlite" --tenant demo --run-id "$n" --evidence "$out/$n.proof.json"
done
cp "$out/evidence.sqlite" "$out/restored.sqlite"
for n in factory insufficient soft; do
 s="$p/samples/IndustrialPlanning/multi-lot/$n.json"
 id=$(node -e 'console.log(JSON.parse(JSON.parse(require("fs").readFileSync(process.argv[1])).payload.fields.details).key.evidenceId)' "$out/$n.archive.json")
 timed "$n.replay" study replay "$s" --database "$out/restored.sqlite" --tenant demo --run-id "$n" --evidence-id "$id"
done
node --input-type=module - "$out" <<'JS'
import fs from 'node:fs';
const d=process.argv[2],get=n=>JSON.parse(JSON.parse(fs.readFileSync(d+'/'+n+'.json')).payload.fields.details);
for(const [n,z] of [['factory','16'],['insufficient',undefined],['soft','27']]){
 const r=get(n+'.report'),a=get(n+'.archive'),b=get(n+'.replay');
 const status=z===undefined?'ProvenInfeasible':'ProvenOptimal';
 if(r.verdict.status!==status||r.verdict.objective!==z||r.verdict.lowerBound!==z||a.key.evidenceId!==b.key.evidenceId||JSON.stringify(a.verdict)!==JSON.stringify(b.verdict))throw Error(n);
 if(n==='factory'&&JSON.stringify(r.trace.deliveries.map(x=>[x.order,x.lot,x.quantity]))!==JSON.stringify([['O1','A','1'],['O1','B','4'],['O2','A','3']]))throw Error('allocation');
 console.log(JSON.stringify({case:n,status,objective:z,deliveries:r.trace?.deliveries,proofBytes:fs.statSync(d+'/'+n+'.proof.json').size,solve:fs.readFileSync(d+'/'+n+'.solve.resources','utf8').trim(),verify:fs.readFileSync(d+'/'+n+'.verify.resources','utf8').trim()}));
}
JS
