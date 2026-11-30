#!/bin/bash
set -eu
umask 077
p=$(cd "$(dirname "$0")/../../.." && pwd)
out="$1";mkdir "$out"
cli="$p/apps/Cli/bin/Release/net10.0/wowdi.dll"
sample="$p/samples/IndustrialScheduling/decomposition"
node "$p/research/IndustrialProductIntegration/schedule-decomposition/generate.mjs" 64 "$out/large.source.json"
timed(){ local n="$1";shift;/usr/bin/time -f 'wallSeconds=%e peakRssKiB=%M' -o "$out/$n.resources" dotnet "$cli" "$@" --format json > "$out/$n.json"; }
source_for(){ if test "$1" = large;then echo "$out/large.source.json";else echo "$sample/$1.json";fi; }
for n in monolithic small large infeasible; do
 s=$(source_for "$n")
 timed "$n.solve" study schedule-solve "$s" --evidence "$out/$n.proof.json"
 timed "$n.verify" study schedule-verify "$s" --evidence "$out/$n.proof.json"
 timed "$n.archive" study archive-advanced "$s" --profile schedule --database "$out/evidence.sqlite" --tenant demo --run-id "$n" --evidence "$out/$n.proof.json"
done
cp "$out/evidence.sqlite" "$out/restored.sqlite"
for n in monolithic small large infeasible; do
 s=$(source_for "$n")
 id=$(node -e 'console.log(JSON.parse(JSON.parse(require("fs").readFileSync(process.argv[1])).payload.fields.details).key.evidenceId)' "$out/$n.archive.json")
 timed "$n.replay" study replay-advanced "$s" --profile schedule --database "$out/restored.sqlite" --tenant demo --run-id "$n" --evidence-id "$id"
done
node --input-type=module - "$out" <<'JS'
import fs from 'node:fs';const d=process.argv[2],get=n=>JSON.parse(JSON.parse(fs.readFileSync(d+'/'+n+'.json')).payload.fields.details);
for(const [n,z,assignments,components] of [['monolithic',[0,15],729,undefined],['small',[0,15],27,3],['large',[0,320],576,64],['infeasible',undefined,63,8]]){
 const v=get(n+'.verify'),a=get(n+'.archive'),r=get(n+'.replay');
 if(v.status!==(z?'ProvenOptimal':'ProvenInfeasible')||JSON.stringify(v.objective)!==JSON.stringify(z)||JSON.stringify(v.bound)!==JSON.stringify(z)||v.checkedAssignments!==assignments||v.componentCount!==components||a.key.evidenceId!==r.key.evidenceId||JSON.stringify(v)!==JSON.stringify(r.verdict))throw Error(n+': '+JSON.stringify(v));
 console.log(JSON.stringify({case:n,...v,proofBytes:fs.statSync(d+'/'+n+'.proof.json').size,solve:fs.readFileSync(d+'/'+n+'.solve.resources','utf8').trim(),verify:fs.readFileSync(d+'/'+n+'.verify.resources','utf8').trim()}));
}
JS
