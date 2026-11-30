#!/bin/bash
set -eu
umask 077
p=$(cd "$(dirname "$0")/../../.." && pwd)
out="$1"; mkdir "$out"
groups="${2:-64}"
cli="$p/apps/Cli/bin/${CONFIGURATION:-Debug}/net10.0/wowdi.dll"
node --input-type=module - "$out" "$groups" <<'JS'
import fs from 'node:fs';
const [out,n]=process.argv.slice(2);
const m={schema:'wowdi.industrial-planning/1',tenantId:'demo',modelId:'fefo-scale',revisionId:'r1',currency:'USD',traceLots:true,orders:[],lots:[],planning:{activities:[]}};
for(let i=0;i<Number(n);i++){
 const item='part'+i,A='A'+i,B='B'+i,day='2026-12-01',site='s'+(i%8);
 m.lots.push({id:A,item,unit:'ea',availableFrom:day,expiresOn:day,qualityStatus:'released'},{id:B,item,unit:'ea',availableFrom:day,expiresOn:'2026-12-11',qualityStatus:'released'});
 m.orders.push({id:'O1-'+i,item,unit:'ea',day,site,quantity:'5',eligibleLots:[A,B],fefoPriority:'1'},{id:'O2-'+i,item,unit:'ea',day,site,quantity:'3',eligibleLots:[A,B],fefoPriority:'3'});
 for(const [lot,max] of [[A,'4'],[B,'5']])m.planning.activities.push({id:'buy-'+lot,kind:'purchase',day,maximum:max,flows:[{item,unit:'ea',day,site,amount:'1',lot}],costs:{raw:'1'}});
}
fs.writeFileSync(out+'/source.json',JSON.stringify(m));
JS
timed(){ local n="$1";shift;/usr/bin/time -f 'wallSeconds=%e userSeconds=%U systemSeconds=%S peakRssKiB=%M' -o "$out/$n.resources" dotnet "$cli" "$@" --format json > "$out/$n.json"; }
timed solve study solve "$out/source.json" --goal min-fefo --evidence "$out/proof.json"
timed verify study verify "$out/source.json" --evidence "$out/proof.json"
timed report study report "$out/source.json" --evidence "$out/proof.json"
node --input-type=module - "$out" "$groups" <<'JS'
import fs from 'node:fs';
const [d,n]=process.argv.slice(2),get=x=>JSON.parse(JSON.parse(fs.readFileSync(d+'/'+x+'.json')).payload.fields.details);
const v=get('verify'),r=get('report'),expected=String(40*Number(n));
if(v.status!=='ProvenOptimal'||v.objective!==expected||v.lowerBound!==expected||JSON.stringify(v)!==JSON.stringify(r.verdict))throw Error('scale oracle');
for(let i=0;i<Number(n);i++){
 const z=r.trace.deliveries.filter(x=>x.order==='O2-'+i);
 if(z.length!==1||z[0].lot!=='A'+i||z[0].quantity!=='3')throw Error('priority allocation');
}
console.log(JSON.stringify({groups:Number(n),orders:2*Number(n),lots:2*Number(n),allocationArcs:4*Number(n),objective:v.objective,bound:v.lowerBound,proofBytes:fs.statSync(d+'/proof.json').size,solve:fs.readFileSync(d+'/solve.resources','utf8').trim(),verify:fs.readFileSync(d+'/verify.resources','utf8').trim()}));
JS
