#!/bin/bash
set -eu
umask 077
p=$(cd "$(dirname "$0")/../../.." && pwd)
out="$1"; mkdir "$out"
cli="$p/apps/Cli/bin/${CONFIGURATION:-Debug}/net10.0/wowdi.dll"
node --input-type=module - "$p" "$out" <<'JS'
import fs from 'node:fs';
const [p,d]=process.argv.slice(2), m=JSON.parse(fs.readFileSync(p+'/samples/IndustrialPlanning/multi-lot/factory.json'));
m.lots.find(l=>l.id==='B').expiresOn=new Date(Date.parse(m.orders[0].day)+10*86400000).toISOString().slice(0,10);
fs.writeFileSync(d+'/source.json',JSON.stringify(m));
JS
timed(){ local n="$1"; shift; /usr/bin/time -f 'wallSeconds=%e peakRssKiB=%M' -o "$out/$n.resources" dotnet "$cli" "$@" --format json > "$out/$n.json"; }
s="$out/source.json"
timed solve study solve "$s" --goal min-fefo --evidence "$out/proof.json"
timed verify study verify "$s" --evidence "$out/proof.json"
timed report study report "$s" --evidence "$out/proof.json"
timed archive study archive "$s" --database "$out/evidence.sqlite" --tenant demo --run-id fefo --evidence "$out/proof.json"
cp "$out/evidence.sqlite" "$out/restored.sqlite"
id=$(node -e 'console.log(JSON.parse(JSON.parse(require("fs").readFileSync(process.argv[1])).payload.fields.details).key.evidenceId)' "$out/archive.json")
timed replay study replay "$s" --database "$out/restored.sqlite" --tenant demo --run-id fefo --evidence-id "$id"
node --input-type=module - "$out" <<'JS'
import fs from 'node:fs';
import crypto from 'node:crypto';
const d=process.argv[2],get=n=>JSON.parse(JSON.parse(fs.readFileSync(d+'/'+n+'.json')).payload.fields.details);
const v=get('verify'),r=get('report'),a=get('archive'),b=get('replay'),e=JSON.parse(fs.readFileSync(d+'/proof.json'));
if(v.status!=='ProvenOptimal'||v.objective!=='40'||v.lowerBound!=='40'||v.objectiveUnit!=='unit-days'||a.key.evidenceId!==b.key.evidenceId||
JSON.stringify(v)!==JSON.stringify(b.verdict)||JSON.stringify(v)!==JSON.stringify(r.verdict)||e.sourceSha256!==crypto.createHash('sha256').update(fs.readFileSync(d+'/source.json')).digest('hex'))throw Error('FEFO replay mismatch');
if(JSON.stringify(r.trace.deliveries.map(x=>[x.order,x.lot,x.quantity]))!==JSON.stringify([['O1','A','1'],['O1','B','4'],['O2','A','3']]))throw Error('allocation');
console.log(JSON.stringify({status:v.status,objective:v.objective,bound:v.lowerBound,unit:v.objectiveUnit,proofBytes:fs.statSync(d+'/proof.json').size,solve:fs.readFileSync(d+'/solve.resources','utf8').trim(),verify:fs.readFileSync(d+'/verify.resources','utf8').trim(),replay:fs.readFileSync(d+'/replay.resources','utf8').trim()}));
JS
