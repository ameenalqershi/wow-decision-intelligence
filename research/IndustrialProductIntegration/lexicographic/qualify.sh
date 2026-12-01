#!/bin/bash
set -eu
umask 077
p=$(cd "$(dirname "$0")/../../.." && pwd)
out="$1";mkdir "$out"
cli="$p/apps/Cli/bin/Release/net10.0/wowdi.dll"
sample="$p/samples/IndustrialPlanning/lexicographic"
timed(){ local n="$1";shift;/usr/bin/time -f 'wallSeconds=%e peakRssKiB=%M' -o "$out/$n.resources" dotnet "$cli" "$@" --format json > "$out/$n.json"; }
for n in cost-first environment-first profit-first quality-first; do
 timed "$n.solve" study lex-solve "$sample/$n.json" --evidence "$out/$n.proof.json"
 timed "$n.verify" study lex-verify "$sample/$n.json" --evidence "$out/$n.proof.json"
 timed "$n.archive" study archive-advanced "$sample/$n.json" --profile lex --database "$out/evidence.sqlite" --tenant demo --run-id "$n" --evidence "$out/$n.proof.json"
done
cp "$out/evidence.sqlite" "$out/restored.sqlite"
for n in cost-first environment-first profit-first quality-first; do
 id=$(node -e 'console.log(JSON.parse(JSON.parse(require("fs").readFileSync(process.argv[1])).payload.fields.details).key.evidenceId)' "$out/$n.archive.json")
 timed "$n.replay" study replay-advanced "$sample/$n.json" --profile lex --database "$out/restored.sqlite" --tenant demo --run-id "$n" --evidence-id "$id"
done
node --input-type=module - "$out" <<'JS'
import fs from 'node:fs';
const d=process.argv[2],get=n=>JSON.parse(JSON.parse(fs.readFileSync(d+'/'+n+'.json')).payload.fields.details);
for(const [n,expected] of [['cost-first',['38','26']],['environment-first',['10','50']],['profit-first',['-42','26']],['quality-first',['0','50','10']]]){
 const v=get(n+'.verify'),a=get(n+'.archive'),r=get(n+'.replay');
 if(v.status!=='ProvenOptimal'||JSON.stringify(v.objectives.map(x=>x.value))!==JSON.stringify(expected)||a.key.evidenceId!==r.key.evidenceId||JSON.stringify(v)!==JSON.stringify(r.verdict))throw Error(n);
 console.log(JSON.stringify({case:n,status:v.status,objectives:v.objectives,cash:v.final.cashSpend,metrics:v.final.metricTotals,proofBytes:fs.statSync(d+'/'+n+'.proof.json').size,solve:fs.readFileSync(d+'/'+n+'.solve.resources','utf8').trim(),verify:fs.readFileSync(d+'/'+n+'.verify.resources','utf8').trim()}));
}
JS
