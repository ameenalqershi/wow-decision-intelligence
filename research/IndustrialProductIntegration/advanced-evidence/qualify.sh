#!/bin/bash
set -eu
umask 077
p=$(cd "$(dirname "$0")/../../.." && pwd)
out="$1";mkdir "$out"
cli="$p/apps/Cli/bin/Release/net10.0/wowdi.dll"
run(){ dotnet "$cli" "$@" --format json; }
timed(){ local name="$1";shift;/usr/bin/time -f 'wallSeconds=%e peakRssKiB=%M' -o "$out/$name.resources" dotnet "$cli" "$@" --format json >"$out/$name.json"; }
for n in schedule joint policy; do
 case "$n" in schedule) source="$p/samples/IndustrialScheduling/factory.json";;joint) source="$p/samples/IndustrialJoint/factory.json";;policy) source="$p/samples/IndustrialJoint/policy.json";;esac
 run study "$n-solve" "$source" --evidence "$out/$n.proof.json" >"$out/$n.solve.json"
 timed "$n.archive" study archive-advanced "$source" --profile "$n" --database "$out/evidence.sqlite" --tenant demo --run-id "$n" --evidence "$out/$n.proof.json"
 run study archive-advanced "$source" --profile "$n" --database "$out/evidence.sqlite" --tenant demo --run-id "$n" --evidence "$out/$n.proof.json" >"$out/$n.retry.json"
done
cp "$out/evidence.sqlite" "$out/restored.sqlite"
for n in schedule joint policy; do
 case "$n" in schedule) source="$p/samples/IndustrialScheduling/factory.json";;joint) source="$p/samples/IndustrialJoint/factory.json";;policy) source="$p/samples/IndustrialJoint/policy.json";;esac
 id=$(node -e 'console.log(JSON.parse(JSON.parse(require("fs").readFileSync(process.argv[1])).payload.fields.details).key.evidenceId)' "$out/$n.archive.json")
 timed "$n.replay" study replay-advanced "$source" --profile "$n" --database "$out/restored.sqlite" --tenant demo --run-id "$n" --evidence-id "$id"
done
node --input-type=module - "$out" <<'JS'
import fs from 'node:fs';
const d=process.argv[2],get=n=>JSON.parse(JSON.parse(fs.readFileSync(d+'/'+n+'.json')).payload.fields.details);
for(const n of ['schedule','joint','policy']){
 const a=get(n+'.archive'),b=get(n+'.retry'),c=get(n+'.replay');
 if(a.key.evidenceId!==b.key.evidenceId||a.key.evidenceId!==c.key.evidenceId||JSON.stringify(a.verdict)!==JSON.stringify(c.verdict)||c.verdict.status!=='ProvenOptimal')throw Error(n);
 console.log(JSON.stringify({case:n,profile:c.manifest.profile,status:c.verdict.status,objective:c.verdict.objective,proofBytes:fs.statSync(d+'/'+n+'.proof.json').size,archive:fs.readFileSync(d+'/'+n+'.archive.resources','utf8').trim(),replay:fs.readFileSync(d+'/'+n+'.replay.resources','utf8').trim()}));
}
JS
