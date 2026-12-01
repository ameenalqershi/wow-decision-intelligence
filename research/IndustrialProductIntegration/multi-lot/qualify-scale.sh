#!/bin/bash
set -eu
umask 077
p=$(cd "$(dirname "$0")/../../.." && pwd)
out="$1";mkdir "$out"
cli="$p/apps/Cli/bin/Release/net10.0/wowdi.dll"
for n in 512 2048; do
 node "$p/research/IndustrialProductIntegration/multi-lot/scale.mjs" "$n" "$out/$n.source.json"
 /usr/bin/time -f 'wallSeconds=%e peakRssKiB=%M' -o "$out/$n.solve.resources" dotnet "$cli" study solve "$out/$n.source.json" --evidence "$out/$n.proof.json" --seconds 30 --format json > "$out/$n.solve.json"
 /usr/bin/time -f 'wallSeconds=%e peakRssKiB=%M' -o "$out/$n.verify.resources" dotnet "$cli" study verify "$out/$n.source.json" --evidence "$out/$n.proof.json" --format json > "$out/$n.verify.json"
 /usr/bin/time -f 'wallSeconds=%e peakRssKiB=%M' -o "$out/$n.report.resources" dotnet "$cli" study report "$out/$n.source.json" --evidence "$out/$n.proof.json" --format json > "$out/$n.report.json"
done
node --input-type=module - "$out" <<'JS'
import fs from 'node:fs';const d=process.argv[2],get=n=>JSON.parse(JSON.parse(fs.readFileSync(d+'/'+n+'.json')).payload.fields.details);
for(const n of [512,2048]){
 const r=get(n+'.report'),v=r.verdict,totals=new Map();
 for(const x of r.trace.deliveries)totals.set(x.order,(totals.get(x.order)||0)+Number(x.quantity));
 if(v.status!=='ProvenOptimal'||v.objective!==String(4*n)||v.lowerBound!==v.objective||totals.size!==n||[...totals.values()].some(x=>x!==2))throw Error('scale '+n);
 console.log(JSON.stringify({orders:n,lots:n,activities:n,allocationArcs:2*n,objective:v.objective,status:v.status,proofBytes:fs.statSync(d+'/'+n+'.proof.json').size,solve:fs.readFileSync(d+'/'+n+'.solve.resources','utf8').trim(),verify:fs.readFileSync(d+'/'+n+'.verify.resources','utf8').trim(),report:fs.readFileSync(d+'/'+n+'.report.resources','utf8').trim()}));
}
JS
