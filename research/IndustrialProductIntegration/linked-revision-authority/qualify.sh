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
# Simulated independent host authority. Never obtain the expected digest from
# the candidate file at replay time. In production this pin must be host-owned.
node --input-type=module - "$out" <<'JS'
import fs from 'node:fs';import crypto from 'node:crypto';
const d=process.argv[2],read=n=>fs.readFileSync(d+'/'+n),hash=b=>crypto.createHash('sha256').update(b).digest('hex');
for(const [base,target,generation] of [['baseline','prior',1],['prior','current',2]]){
 const a=read(base+'.source.json'),b=read(target+'.source.json'),x=JSON.parse(a),y=JSON.parse(b);
 const auth={schema:'wowdi.linked-revision-authority/1',tenantId:x.tenantId,modelId:x.modelId,generation,
 baselineRevisionId:x.revisionId,baselineSourceSha256:hash(a),targetRevisionId:y.revisionId,targetSourceSha256:hash(b),
 snapshotSha256:hash(read(base+'.snapshot.json')),prefixGroups:120};
 const bytes=Buffer.from(JSON.stringify(auth));
 fs.writeFileSync(d+'/'+target+'.authority.json',bytes);
 if(target==='current')fs.writeFileSync(d+'/trusted-host-pin.txt',hash(bytes));
}
const a=JSON.parse(read('current.authority.json'));a.generation=3;
fs.writeFileSync(d+'/tampered.authority.json',JSON.stringify(a));
const s=JSON.parse(read('prior.snapshot.json'));s.states.pop();
const bytes=Buffer.from(JSON.stringify(s));fs.writeFileSync(d+'/forged.snapshot.json',bytes);
const pinned={...JSON.parse(read('current.authority.json')),snapshotSha256:hash(bytes)};
const raw=Buffer.from(JSON.stringify(pinned));fs.writeFileSync(d+'/forged.authority.json',raw);
fs.writeFileSync(d+'/forged-test-pin.txt',hash(raw));
JS
pin=$(cat "$out/trusted-host-pin.txt")
timed cold study verify "$out/current.source.json" --evidence "$out/current.proof.json"
timed authorized study linked-authorized-replay "$out/current.source.json" --evidence "$out/current.proof.json" --baseline "$out/prior.source.json" --snapshot "$out/prior.snapshot.json" --trusted-tenant demo --authority "$out/current.authority.json" --current-authority-sha256 "$pin"
# Even the old historical operation is a valid mathematical replay.
timed historical study linked-verifier-replay "$out/prior.source.json" --evidence "$out/prior.proof.json" --baseline "$out/baseline.source.json" --snapshot "$out/baseline.snapshot.json" --trusted-tenant demo --prefix-groups 120
reject(){ local n="$1";shift;local rc=0;dotnet "$cli" study linked-authorized-replay "$@" --format json > "$out/$n.rejected.json" || rc=$?;test "$rc" = 4; }
reject rollback "$out/prior.source.json" --evidence "$out/prior.proof.json" --baseline "$out/baseline.source.json" --snapshot "$out/baseline.snapshot.json" --trusted-tenant demo --authority "$out/prior.authority.json" --current-authority-sha256 "$pin"
reject altered "$out/current.source.json" --evidence "$out/current.proof.json" --baseline "$out/prior.source.json" --snapshot "$out/prior.snapshot.json" --trusted-tenant demo --authority "$out/tampered.authority.json" --current-authority-sha256 "$pin"
reject wrong-tenant "$out/current.source.json" --evidence "$out/current.proof.json" --baseline "$out/prior.source.json" --snapshot "$out/prior.snapshot.json" --trusted-tenant other --authority "$out/current.authority.json" --current-authority-sha256 "$pin"
reject wrong-snapshot "$out/current.source.json" --evidence "$out/current.proof.json" --baseline "$out/prior.source.json" --snapshot "$out/baseline.snapshot.json" --trusted-tenant demo --authority "$out/current.authority.json" --current-authority-sha256 "$pin"
reject stale-proof "$out/current.source.json" --evidence "$out/prior.proof.json" --baseline "$out/prior.source.json" --snapshot "$out/prior.snapshot.json" --trusted-tenant demo --authority "$out/current.authority.json" --current-authority-sha256 "$pin"
reject forged-math "$out/current.source.json" --evidence "$out/current.proof.json" --baseline "$out/prior.source.json" --snapshot "$out/forged.snapshot.json" --trusted-tenant demo --authority "$out/forged.authority.json" --current-authority-sha256 "$(cat "$out/forged-test-pin.txt")"
node --input-type=module - "$out" <<'JS'
import fs from 'node:fs';const d=process.argv[2],get=n=>JSON.parse(JSON.parse(fs.readFileSync(d+'/'+n+'.json')).payload.fields.details),resource=n=>fs.readFileSync(d+'/'+n+'.resources','utf8').trim();
const a=get('authorized'),c=get('cold'),v=c.verdict??c.result??c,r=a.result.replay,h=get('historical');
if(a.generation!==2||a.authoritySha256!==fs.readFileSync(d+'/trusted-host-pin.txt','utf8')||r.verdict.status!=='ProvenOptimal'||r.reusedGroups!==120||JSON.stringify(r.verdict)!==JSON.stringify(v)||h.replay.verdict.status!=='ProvenOptimal')throw Error('authorized replay mismatch');
console.log(JSON.stringify({generation:a.generation,objective:r.verdict.objective,bound:r.verdict.lowerBound,groups:r.reusedGroups,revalidated:a.result.revalidatedTransitions,executed:r.executedTransitions,authorityBytes:fs.statSync(d+'/current.authority.json').size,cold:resource('cold'),authorized:resource('authorized'),historical:resource('historical')}));
console.log('Six independent-process refusals: exit 4 (whole bundle rollback, altered authority, tenant, wrong snapshot, stale proof, forged math with pinned digest).');
JS
