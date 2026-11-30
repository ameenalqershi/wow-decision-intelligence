#!/bin/bash
set -eu
umask 077
p=$(cd "$(dirname "$0")/../../.." && pwd)
d="$p/research/IndustrialProductIntegration/industrial-source-qualification"
sample="$p/samples/IndustrialPlanning"
cli="$p/apps/Cli/bin/Release/net10.0/wowdi.dll"
out="$1";mkdir "$out"
run(){ local name=$1;shift; /usr/bin/time -f '%e %M' -o "$out/$name.resources" /usr/bin/dotnet "$cli" "$@" --format json >"$out/$name.json"; }
run minimal-import study import-erp "$sample/erp/mapping.json" --output "$out/minimal.source.json"
run minimal-assess study assess "$out/minimal.source.json"
run base-solve study solve "$sample/factory.json" --evidence "$out/base.proof.json"
run base-verify study verify "$sample/factory.json" --evidence "$out/base.proof.json"
run base-report study report "$sample/factory.json" --evidence "$out/base.proof.json"
for f in "$sample"/scenarios/*.json; do
 n=$(basename "$f" .json)
 run "$n-scenario" study scenario "$sample/factory.json" --changes "$f" --output "$out/$n.source.json"
 run "$n-solve" study solve "$out/$n.source.json" --evidence "$out/$n.proof.json"
 run "$n-verify" study verify "$out/$n.source.json" --evidence "$out/$n.proof.json"
 run "$n-report" study report "$out/$n.source.json" --evidence "$out/$n.proof.json"
 run "$n-compare" study compare "$sample/factory.json" --evidence "$out/base.proof.json" --revised "$out/$n.source.json" --revised-evidence "$out/$n.proof.json"
done
node -e 'let f=require("fs"),a=JSON.parse(f.readFileSync(process.argv[1])),b=JSON.parse(f.readFileSync(process.argv[2]));a.revisionId="line-and-shift";a.changes.push(...b.changes);f.writeFileSync(process.argv[3],JSON.stringify(a));' "$sample/scenarios/new-line.json" "$sample/scenarios/short-shift.json" "$out/line-and-shift.patch.json"
n=line-and-shift
run "$n-scenario" study scenario "$sample/factory.json" --changes "$out/$n.patch.json" --output "$out/$n.source.json"
run "$n-solve" study solve "$out/$n.source.json" --evidence "$out/$n.proof.json"
run "$n-verify" study verify "$out/$n.source.json" --evidence "$out/$n.proof.json"
run "$n-report" study report "$out/$n.source.json" --evidence "$out/$n.proof.json"
for mode in independent coupled; do
 node "$d/generate-annual.mjs" "$out/$mode-erp" "$mode" >"$out/$mode.expected.json"
 run "$mode-import" study import-erp "$out/$mode-erp/mapping.json" --output "$out/$mode.source.json"
 run "$mode-solve" study solve "$out/$mode.source.json" --seconds 60 --evidence "$out/$mode.proof.json"
 run "$mode-verify" study verify "$out/$mode.source.json" --evidence "$out/$mode.proof.json"
done
# Nonintegral relaxation must not be labelled optimal.
cat >"$out/integer.source.json" <<'JSON'
{"schema":"wowdi.industrial-planning/1","tenantId":"demo","modelId":"integer-gap","revisionId":"r1","currency":"USD","orders":[{"id":"O","item":"part","unit":"ea","day":"2026-11-02","quantity":"3"}],"planning":{"activities":[{"id":"pack","kind":"purchase","day":"2026-11-02","maximum":"2","integer":true,"flows":[{"item":"part","unit":"ea","day":"2026-11-02","amount":"2"}],"costs":{"raw":"1"}},{"id":"each","kind":"purchase","day":"2026-11-02","maximum":"3","flows":[{"item":"part","unit":"ea","day":"2026-11-02","amount":"1"}],"costs":{"raw":"3"}}]}}
JSON
run integer-solve study solve "$out/integer.source.json" --evidence "$out/integer.proof.json"
run integer-verify study verify "$out/integer.source.json" --evidence "$out/integer.proof.json"
run coupled-archive study archive "$out/coupled-erp/mapping.json" --erp --evidence "$out/coupled.proof.json" --database "$out/evidence.sqlite" --tenant demo --run-id year-run
id=$(node -e 'let x=JSON.parse(JSON.parse(require("fs").readFileSync(process.argv[1])).payload.fields.details);console.log(x.key.evidenceId)' "$out/coupled-archive.json")
cp "$out/evidence.sqlite" "$out/restored.sqlite"
run coupled-replay study replay "$out/coupled-erp/mapping.json" --erp --database "$out/restored.sqlite" --tenant demo --run-id year-run --evidence-id "$id"
node - "$out" <<'JS'
const fs=require('fs'),p=process.argv[2];
const get=n=>JSON.parse(JSON.parse(fs.readFileSync(p+'/'+n+'.json')).payload.fields.details);
const measure=n=>{let [wall,peak]=fs.readFileSync(p+'/'+n+'.resources','utf8').trim().split(/\s+/).map(Number);return {seconds:wall,peakKiB:peak};};
let scenarios=fs.readdirSync(p).filter(n=>n.endsWith('-report.json')).map(n=>{let name=n.slice(0,-12),x=get(name+'-report');return {name,...x.verdict,proofBytes:fs.statSync(p+'/'+name+'.proof.json').size,solve:measure(name+'-solve'),verify:measure(name+'-verify')};});
let scale=['independent','coupled','integer'].map(n=>({name:n,...get(n+'-verify'),method:get(n+'-solve').method,sourceBytes:fs.statSync(p+'/'+n+'.source.json').size,proofBytes:fs.statSync(p+'/'+n+'.proof.json').size,import:n==='integer'?null:measure(n+'-import'),solve:measure(n+'-solve'),verify:measure(n+'-verify')}));
for(const s of scale.slice(0,2)){let e=JSON.parse(fs.readFileSync(p+'/'+s.name+'.expected.json'));if(s.status!=='ProvenOptimal'||Number(s.objective)!==e.expected||s.objective!==s.lowerBound)throw Error('scale mismatch '+s.name);}
if(scale[2].status!=='CertifiedGap'||scale[2].objective!=='4'||scale[2].lowerBound!=='3/2')throw Error('integer mismatch');
const a=get('coupled-archive'),b=get('coupled-replay');if(a.key.evidenceId!==b.key.evidenceId||a.verdict.objective!==b.verdict.objective)throw Error('archive mismatch');
const compact=x=>({name:x.name,status:x.status,objective:x.objective,lowerBound:x.lowerBound,cashSpend:x.cashSpend,shortfallPenalty:x.shortfallPenalty,contradictionMargin:x.contradictionMargin,method:x.method,sourceBytes:x.sourceBytes,proofBytes:x.proofBytes,import:x.import,solve:x.solve,verify:x.verify});
let summary={scenarios:scenarios.map(compact),scale:scale.map(compact),archive:measure('coupled-archive'),replay:measure('coupled-replay'),evidenceId:a.key.evidenceId};
fs.writeFileSync(p+'/summary.json',JSON.stringify(summary,null,2));console.log(JSON.stringify(summary));
JS
