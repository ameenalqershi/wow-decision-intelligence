#!/bin/bash
set -eu
umask 077
p=$(cd "$(dirname "$0")/../../.." && pwd)
out="$1";mkdir "$out"
cli="$p/apps/Cli/bin/Release/net10.0/wowdi.dll"
sample="$p/samples/IndustrialPlanning/pareto"
timed(){ local n="$1";shift;/usr/bin/time -f 'wallSeconds=%e peakRssKiB=%M' -o "$out/$n.resources" dotnet "$cli" "$@" --format json > "$out/$n.json"; }
for n in tradeoffs four-objectives infeasible;do
 s="$sample/$n.json"
 timed "$n.solve" study pareto-solve "$s" --evidence "$out/$n.proof.json"
 timed "$n.verify" study pareto-verify "$s" --evidence "$out/$n.proof.json"
 timed "$n.archive" study archive-advanced "$s" --profile pareto --database "$out/evidence.sqlite" --tenant demo --run-id "$n" --evidence "$out/$n.proof.json"
done
cp "$out/evidence.sqlite" "$out/restored.sqlite"
for n in tradeoffs four-objectives infeasible;do
 s="$sample/$n.json"
 id=$(node -e 'console.log(JSON.parse(JSON.parse(require("fs").readFileSync(process.argv[1])).payload.fields.details).key.evidenceId)' "$out/$n.archive.json")
 timed "$n.replay" study replay-advanced "$s" --profile pareto --database "$out/restored.sqlite" --tenant demo --run-id "$n" --evidence-id "$id"
done
node --input-type=module - "$out" <<'JS'
import fs from 'node:fs';const d=process.argv[2],get=n=>JSON.parse(JSON.parse(fs.readFileSync(d+'/'+n+'.json')).payload.fields.details);
const expected={tradeoffs:[[4,16],[6,13],[8,10],[10,7],[12,4]],'four-objectives':[[-32,10,8,8],[-30,7,6,10],[-28,4,4,12]],infeasible:[]};
for(const [n,points] of Object.entries(expected)){
 const s=get(n+'.solve'),v=get(n+'.verify'),a=get(n+'.archive'),r=get(n+'.replay');
 const status=points.length?'ProvenCompleteFrontier':'ProvenInfeasible',key=x=>x.map(String).join('|');
 if(s.status!==status||v.status!==status||v.checkedAssignments!==625||JSON.stringify(v.points.map(p=>key(p.values)).sort())!==JSON.stringify(points.map(key).sort())||JSON.stringify(s.verdict)!==JSON.stringify(v)||a.key.evidenceId!==r.key.evidenceId||JSON.stringify(v)!==JSON.stringify(r.verdict))throw Error(n+': '+JSON.stringify(v));
 console.log(JSON.stringify({case:n,status,points:v.points.map(p=>p.values),units:v.units,checkedAssignments:v.checkedAssignments,feasibleVectors:v.feasibleVectors,proofBytes:fs.statSync(d+'/'+n+'.proof.json').size,solve:fs.readFileSync(d+'/'+n+'.solve.resources','utf8').trim(),verify:fs.readFileSync(d+'/'+n+'.verify.resources','utf8').trim()}));
}
JS
