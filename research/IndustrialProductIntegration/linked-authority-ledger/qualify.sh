#!/bin/bash
set -eu
umask 077
p=$(cd "$(dirname "$0")/../../.." && pwd)
out="$1";mkdir "$out"
cli="$p/apps/Cli/bin/Release/net10.0/wowdi.dll"
node "$p/research/IndustrialProductIntegration/multi-capacity/generate.mjs" 128 4 8 "$out/baseline.source.json" coupled
node --input-type=module - "$out" <<'JS'
import fs from 'node:fs';
const d=process.argv[2],base=JSON.parse(fs.readFileSync(d+'/baseline.source.json'));
for(const [name,cost] of [['prior','7'],['current','9']]){
 const m=structuredClone(base);m.revisionId=name;m.planning.activities.find(a=>a.id==='slow127').costs.raw=cost;
 fs.writeFileSync(d+'/'+name+'.source.json',JSON.stringify(m));
}
JS
timed(){ local n="$1";shift;/usr/bin/time -f 'wallSeconds=%e peakRssKiB=%M' -o "$out/$n.resources" dotnet "$cli" "$@" --format json > "$out/$n.json"; }
for n in baseline prior current;do
 timed "$n.solve" study solve "$out/$n.source.json" --evidence "$out/$n.proof.json"
done
for n in baseline prior;do
 timed "$n.capture" study linked-verifier-save "$out/$n.source.json" --evidence "$out/$n.proof.json" --snapshot "$out/$n.snapshot.json" --trusted-tenant demo --prefix-groups 120
done
timed init study linked-ledger-init --database "$out/authority.sqlite"
timed first study linked-ledger-advance "$out/prior.source.json" --baseline "$out/baseline.source.json" --evidence "$out/prior.proof.json" --snapshot "$out/baseline.snapshot.json" --trusted-tenant demo --database "$out/authority.sqlite" --expected-head genesis --prefix-groups 120
cp "$out/authority.sqlite" "$out/old.sqlite"
digest(){ node -e 'console.log(JSON.parse(JSON.parse(require("fs").readFileSync(process.argv[1])).payload.fields.details).authoritySha256)' "$out/$1.json"; }
first=$(digest first)
timed second study linked-ledger-advance "$out/current.source.json" --baseline "$out/prior.source.json" --evidence "$out/current.proof.json" --snapshot "$out/prior.snapshot.json" --trusted-tenant demo --database "$out/authority.sqlite" --expected-head "$first" --prefix-groups 120
second=$(digest second)
timed cold study verify "$out/current.source.json" --evidence "$out/current.proof.json"
timed replay study linked-ledger-replay "$out/current.source.json" --baseline "$out/prior.source.json" --evidence "$out/current.proof.json" --snapshot "$out/prior.snapshot.json" --trusted-tenant demo --database "$out/authority.sqlite" --expected-head "$second"
reject(){ local n="$1";shift;local rc=0;dotnet "$cli" study "$@" --format json > "$out/$n.rejected.json" || rc=$?;test "$rc" = 4; }
reject stale-head linked-ledger-advance "$out/current.source.json" --baseline "$out/prior.source.json" --evidence "$out/current.proof.json" --snapshot "$out/prior.snapshot.json" --trusted-tenant demo --database "$out/authority.sqlite" --expected-head "$first" --prefix-groups 120
reject old-revision linked-ledger-replay "$out/prior.source.json" --baseline "$out/baseline.source.json" --evidence "$out/prior.proof.json" --snapshot "$out/baseline.snapshot.json" --trusted-tenant demo --database "$out/authority.sqlite"
reject restored-old-db linked-ledger-replay "$out/prior.source.json" --baseline "$out/baseline.source.json" --evidence "$out/prior.proof.json" --snapshot "$out/baseline.snapshot.json" --trusted-tenant demo --database "$out/old.sqlite" --expected-head "$second"
reject tenant linked-ledger-replay "$out/current.source.json" --baseline "$out/prior.source.json" --evidence "$out/current.proof.json" --snapshot "$out/prior.snapshot.json" --trusted-tenant other --database "$out/authority.sqlite"
reject proof linked-ledger-replay "$out/current.source.json" --baseline "$out/prior.source.json" --evidence "$out/prior.proof.json" --snapshot "$out/prior.snapshot.json" --trusted-tenant demo --database "$out/authority.sqlite"
node --input-type=module - "$out" <<'JS'
import fs from 'node:fs';const d=process.argv[2],get=n=>JSON.parse(JSON.parse(fs.readFileSync(d+'/'+n+'.json')).payload.fields.details),resource=n=>fs.readFileSync(d+'/'+n+'.resources','utf8').trim();
const a=get('first'),b=get('second'),r=get('replay'),c=get('cold'),v=c.verdict??c.result??c;
if(a.generation!==1||b.generation!==2||JSON.stringify(b)!==JSON.stringify(r)||JSON.stringify(v)!==JSON.stringify(r.result.replay.verdict))throw Error('ledger mismatch');
console.log(JSON.stringify({generation:r.generation,objective:v.objective,bound:v.lowerBound,groups:r.result.replay.reusedGroups,dbBytes:fs.statSync(d+'/authority.sqlite').size,first:resource('first'),second:resource('second'),replay:resource('replay'),cold:resource('cold')}));
console.log('Five separate-process rejections: stale head, old revision, restored old DB with current external pin, tenant, stale proof.');
JS
