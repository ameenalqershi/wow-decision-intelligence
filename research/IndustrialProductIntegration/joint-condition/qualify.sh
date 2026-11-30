#!/bin/bash
set -eu
umask 077
p=$(cd "$(dirname "$0")/../../.." && pwd)
out="$1"; mkdir "$out"
cli="$p/apps/Cli/bin/Release/net10.0/wowdi.dll"
sample="$p/samples/IndustrialJoint"
timed(){ local n="$1"; shift; /usr/bin/time -f 'wallSeconds=%e peakRssKiB=%M' -o "$out/$n.resources" dotnet "$cli" "$@" --format json > "$out/$n.json"; }
for n in condition condition-expanded condition-overdue; do
 timed "$n.solve" study joint-solve "$sample/$n.json" --evidence "$out/$n.proof.json"
 timed "$n.verify" study joint-verify "$sample/$n.json" --evidence "$out/$n.proof.json"
 timed "$n.archive" study archive-advanced "$sample/$n.json" --profile joint --database "$out/evidence.sqlite" --tenant demo --run-id "$n" --evidence "$out/$n.proof.json"
done
cp "$out/evidence.sqlite" "$out/restored.sqlite"
for n in condition condition-expanded condition-overdue; do
 id=$(node -e 'console.log(JSON.parse(JSON.parse(require("fs").readFileSync(process.argv[1])).payload.fields.details).key.evidenceId)' "$out/$n.archive.json")
 timed "$n.replay" study replay-advanced "$sample/$n.json" --profile joint --database "$out/restored.sqlite" --tenant demo --run-id "$n" --evidence-id "$id"
done
node --input-type=module - "$out" <<'JS'
import fs from 'node:fs';
const d=process.argv[2],get=n=>JSON.parse(JSON.parse(fs.readFileSync(d+'/'+n+'.json')).payload.fields.details);
for(const [n,z] of [['condition','15'],['condition-expanded','9'],['condition-overdue',undefined]]){
 const v=get(n+'.verify'),a=get(n+'.archive'),r=get(n+'.replay');
 if(v.status!==(z?'ProvenOptimal':'ProvenInfeasible')||v.objective!==z||v.bound!==z||a.key.evidenceId!==r.key.evidenceId||JSON.stringify(v)!==JSON.stringify(r.verdict))throw Error(n);
 console.log(JSON.stringify({case:n,status:v.status,objective:v.objective,bound:v.bound,proofBytes:fs.statSync(d+'/'+n+'.proof.json').size,solve:fs.readFileSync(d+'/'+n+'.solve.resources','utf8').trim(),verify:fs.readFileSync(d+'/'+n+'.verify.resources','utf8').trim()}));
}
JS
