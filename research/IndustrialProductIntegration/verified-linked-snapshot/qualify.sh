#!/bin/bash
set -eu
umask 077
p=$(cd "$(dirname "$0")/../../.." && pwd)
out="$1";mkdir "$out"
cli="$p/apps/Cli/bin/Release/net10.0/wowdi.dll"
node "$p/research/IndustrialProductIntegration/multi-capacity/generate.mjs" 128 4 8 "$out/baseline.source.json" coupled
node --input-type=module - "$out" <<'JS'
import fs from 'node:fs';const d=process.argv[2],base=JSON.parse(fs.readFileSync(d+'/baseline.source.json'));
for(const [name,id] of [['revised','slow127'],['fallback','slow0']]){
 const m=structuredClone(base);m.revisionId=name;m.planning.activities.find(a=>a.id===id).costs.raw='7';
 fs.writeFileSync(d+'/'+name+'.source.json',JSON.stringify(m));
}
JS
timed(){ local n="$1";shift;/usr/bin/time -f 'wallSeconds=%e peakRssKiB=%M' -o "$out/$n.resources" dotnet "$cli" "$@" --format json > "$out/$n.json"; }
for n in baseline revised fallback;do
 timed "$n.solve" study solve "$out/$n.source.json" --evidence "$out/$n.proof.json"
done
timed capture study linked-verifier-save "$out/baseline.source.json" --evidence "$out/baseline.proof.json" --snapshot "$out/snapshot.json" --trusted-tenant demo --prefix-groups 120
cp "$out/snapshot.json" "$out/restored.snapshot.json"
replay(){ local n="$1" snapshot="$2" tenant="$3";shift 3;dotnet "$cli" study linked-verifier-replay "$out/$n.source.json" --evidence "$out/$n.proof.json" --baseline "$out/baseline.source.json" --snapshot "$snapshot" --trusted-tenant "$tenant" --prefix-groups 120 --format json "$@"; }
for n in revised fallback;do
 timed "$n.cold" study verify "$out/$n.source.json" --evidence "$out/$n.proof.json"
 timed "$n.restore" study linked-verifier-replay "$out/$n.source.json" --evidence "$out/$n.proof.json" --baseline "$out/baseline.source.json" --snapshot "$out/restored.snapshot.json" --trusted-tenant demo --prefix-groups 120
done
node --input-type=module - "$out" <<'JS'
import fs from 'node:fs';const d=process.argv[2],s=JSON.parse(fs.readFileSync(d+'/snapshot.json'));
for(const [name,mutate] of [['missing',x=>x.states.pop()],['cost',x=>x.states[0].cost='-1'],['build',x=>x.verifierBuild='old'],['revision',x=>x.revisionId='obsolete']]){
 const t=structuredClone(s);mutate(t);fs.writeFileSync(d+'/'+name+'.snapshot.json',JSON.stringify(t));
}
JS
for n in missing cost build revision tenant;do
 file="$out/$n.snapshot.json";tenant=demo
 if test "$n" = tenant;then file="$out/snapshot.json";tenant=other;fi
 rc=0;replay revised "$file" "$tenant" > "$out/$n.rejected.json" || rc=$?
 test "$rc" = 4
done
node --input-type=module - "$out" <<'JS'
import fs from 'node:fs';const d=process.argv[2],get=n=>JSON.parse(JSON.parse(fs.readFileSync(d+'/'+n+'.json')).payload.fields.details),resource=n=>fs.readFileSync(d+'/'+n+'.resources','utf8').trim();
console.log(JSON.stringify({capture:get('capture'),resources:resource('capture')}));
for(const n of ['revised','fallback']){
 const m=get(n+'.restore'),r=m.replay,c=get(n+'.cold'),v=c.verdict??c.result??c;
 if(r.verdict.status!=='ProvenOptimal'||JSON.stringify(v)!==JSON.stringify(r.verdict)||r.executedTransitions+r.reusedTransitions!==r.verdict.checkedAssignments||
  (n==='revised'?(r.reusedGroups!==120||m.revalidatedTransitions!==r.reusedTransitions):(r.reusedGroups!==0||m.prefixMatched)))throw Error(n);
 console.log(JSON.stringify({case:n,objective:r.verdict.objective,bound:r.verdict.lowerBound,groups:r.reusedGroups,revalidated:m.revalidatedTransitions,executed:r.executedTransitions,totalWork:m.revalidatedTransitions+r.executedTransitions,cold:resource(n+'.cold'),restore:resource(n+'.restore')}));
}
console.log('Five separate-process tamper/scope refusals: exit 4.');
JS
