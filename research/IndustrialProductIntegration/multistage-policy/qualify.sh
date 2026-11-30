#!/bin/bash
set -eu
umask 077
p=$(cd "$(dirname "$0")/../../.." && pwd)
out="$1";mkdir "$out"
cli="$p/apps/Cli/bin/Release/net10.0/wowdi.dll"
sample="$p/samples/IndustrialJoint"
timed(){ local n="$1";shift;/usr/bin/time -f 'wallSeconds=%e peakRssKiB=%M' -o "$out/$n.resources" dotnet "$cli" "$@" --format json > "$out/$n.json"; }
for n in policy policy-revealed policy-hidden policy-multistage-cvar policy-risk-expected policy-risk-tail; do
 timed "$n.solve" study policy-solve "$sample/$n.json" --evidence "$out/$n.proof.json"
 timed "$n.verify" study policy-verify "$sample/$n.json" --evidence "$out/$n.proof.json"
 timed "$n.archive" study archive-advanced "$sample/$n.json" --profile policy --database "$out/evidence.sqlite" --tenant demo --run-id "$n" --evidence "$out/$n.proof.json"
done
cp "$out/evidence.sqlite" "$out/restored.sqlite"
for n in policy policy-revealed policy-hidden policy-multistage-cvar policy-risk-expected policy-risk-tail; do
 id=$(node -e 'console.log(JSON.parse(JSON.parse(require("fs").readFileSync(process.argv[1])).payload.fields.details).key.evidenceId)' "$out/$n.archive.json")
 timed "$n.replay" study replay-advanced "$sample/$n.json" --profile policy --database "$out/restored.sqlite" --tenant demo --run-id "$n" --evidence-id "$id"
done
set +e
dotnet "$cli" study policy-verify "$sample/policy-hidden.json" --evidence "$out/policy-revealed.proof.json" --format json > "$out/stale.json"
rc=$?
set -e
test "$rc" = 4
node --input-type=module - "$out" <<'JS'
import fs from 'node:fs';
const d=process.argv[2],get=n=>JSON.parse(JSON.parse(fs.readFileSync(d+'/'+n+'.json')).payload.fields.details);
for(const n of ['policy','policy-revealed','policy-hidden','policy-multistage-cvar','policy-risk-expected','policy-risk-tail']){
 const a=get(n+'.verify'),b=get(n+'.archive'),c=get(n+'.replay');
 if(a.status!=='ProvenOptimal'||a.objective!==a.bound||b.key.evidenceId!==c.key.evidenceId||JSON.stringify(a)!==JSON.stringify(c.verdict))throw Error(n);
 if(n==='policy-revealed'&&a.objective!=='12'||(n==='policy'||n==='policy-hidden')&&a.objective!=='15')throw Error(n);
 if(n==="policy-risk-expected"&&(a.objective!=="13"||a.worstCost!=="85"||a.sharedMask!==3))throw Error(n);
 if(n==="policy-risk-tail"&&(a.objective!=="21"||a.conditionalTailCost!=="21"||a.sharedMask!==0))throw Error(n);
 console.log(JSON.stringify({case:n,objective:a.objective,bound:a.bound,expected:a.expectedCost,worst:a.worstCost,tail:a.conditionalTailCost,decisions:a.informationDecisions,evaluations:a.evaluations,proofBytes:fs.statSync(d+'/'+n+'.proof.json').size,solve:fs.readFileSync(d+'/'+n+'.solve.resources','utf8').trim(),verify:fs.readFileSync(d+'/'+n+'.verify.resources','utf8').trim()}));
}
JS
