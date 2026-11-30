#!/bin/bash
set -eu
p=$(cd "$(dirname "$0")/../../.." && pwd)
d="$p/research/IndustrialProductIntegration/revision-qualification"
export WOWDI_UADIE_ENABLED=true
export WOWDI_UADIE_DOTNET=/usr/bin/dotnet
export WOWDI_UADIE_BOOTSTRAP="$p/src/Runtime.WorkerBootstrap/bin/Release/net10.0/WowDi.Runtime.WorkerBootstrap.dll"
export WOWDI_UADIE_WORKER="$p/apps/Uadie.Worker/bin/Release/net10.0/WowDi.Uadie.Worker.dll"
self="/sys/fs/cgroup$(cut -d: -f3 /proc/self/cgroup)"
test "$(basename "$self")" = supervisor
export WOWDI_UADIE_CGROUP="$(dirname "$self")"
printf '+cpu +memory +pids' > "$WOWDI_UADIE_CGROUP/cgroup.subtree_control"
cli="$p/apps/Cli/bin/Release/net10.0/wowdi.dll"
out="$1"; mkdir "$out"
base="$p/research/IndustrialProductIntegration/source-input/factory.udir.json"
dotnet "$cli" solve "$base" --run-id prior --evidence "$out/prior.evidence.json" --format json > "$out/prior.solve.json"
for n in changed capacity offset; do
 dotnet "$cli" solve "$d/$n.udir.json" --run-id "$n-inc" --incremental --previous-model "$base" --previous-evidence "$out/prior.evidence.json" --previous-run-id prior --evidence "$out/$n.inc.evidence.json" --format json > "$out/$n.inc.json" || { cat "$out/$n.inc.json"; exit 1; }
 dotnet "$cli" solve "$d/$n.udir.json" --run-id "$n-full" --evidence "$out/$n.full.evidence.json" --format json > "$out/$n.full.json"
 dotnet "$cli" decision verify "$d/$n.udir.json" --run-id "$n-inc" --evidence "$out/$n.inc.evidence.json" --format json > "$out/$n.replay.json"
 node -e 'let f=require("fs"),p=process.argv[1],a=JSON.parse(f.readFileSync(p+".inc.json")).payload.fields,b=JSON.parse(f.readFileSync(p+".full.json")).payload.fields,c=JSON.parse(f.readFileSync(p+".replay.json")).payload.fields;if(a.status!=="Optimal"||a.objective!==b.objective||a.bound!==b.bound||a.objective!==c.objective||c.verified!=="true")process.exit(1);console.log(JSON.stringify({case:process.argv[2],objective:a.objective,mode:a.revisionMode,reused:a.reusedProducts,solved:a.reoptimizedProducts,incrementalMs:a.elapsedMs,fullMs:b.elapsedMs,peak:a.workerPeakBytes,verified:c.verified}));' "$out/$n" "$n"
done
set +e
dotnet "$cli" solve "$d/changed.udir.json" --run-id invalid --incremental --previous-model "$base" --previous-evidence "$out/prior.evidence.json" --previous-run-id wrong --evidence "$out/invalid.evidence.json" --format json > "$out/stale.json"
rc=$?
set -e
test "$rc" = 2; test ! -e "$out/invalid.evidence.json"
test -z "$(find "$WOWDI_UADIE_CGROUP" -maxdepth 1 -name 'wowdi-*' -print)"
dotnet "$cli" solve "$d/coupled-prior.udir.json" --run-id coupled-prior --evidence "$out/coupled-prior.evidence.json" --format json > "$out/coupled-prior.solve.json"
dotnet "$cli" solve "$d/coupled-next.udir.json" --run-id coupled-inc --incremental --previous-model "$d/coupled-prior.udir.json" --previous-evidence "$out/coupled-prior.evidence.json" --previous-run-id coupled-prior --evidence "$out/coupled-inc.evidence.json" --format json > "$out/coupled-inc.json"
dotnet "$cli" solve "$d/coupled-next.udir.json" --run-id coupled-full --evidence "$out/coupled-full.evidence.json" --format json > "$out/coupled-full.json"
dotnet "$cli" decision verify "$d/coupled-next.udir.json" --run-id coupled-inc --evidence "$out/coupled-inc.evidence.json" --format json > "$out/coupled-replay.json"
node -e 'let f=require("fs"),p=process.argv[1],get=n=>JSON.parse(f.readFileSync(p+"/"+n+".json")).payload.fields,a=get("coupled-prior.solve"),b=get("coupled-inc"),c=get("coupled-full"),e=get("coupled-replay");if(a.objective!=="25"||b.objective!=="45"||b.revisionMode!=="FullFallback"||c.objective!==b.objective||e.verified!=="true")process.exit(1);console.log(JSON.stringify({case:"coupled",prior:a.objective,restrictedObjective:65,global:b.objective,mode:b.revisionMode,reused:b.reusedProducts,solved:b.reoptimizedProducts,elapsedMs:b.elapsedMs,fullMs:c.elapsedMs,verified:e.verified}));' "$out"
node -e 'let f=require("fs"),a=JSON.parse(f.readFileSync(process.argv[1]));let p=JSON.parse(Buffer.from(a.proof,"base64"));p.receipt.objective="0";a.proof=Buffer.from(JSON.stringify(p)).toString("base64");f.writeFileSync(process.argv[2],JSON.stringify(a));' "$out/prior.evidence.json" "$out/tampered.evidence.json"
set +e
dotnet "$cli" solve "$d/changed.udir.json" --run-id tamper --incremental --previous-model "$base" --previous-evidence "$out/tampered.evidence.json" --previous-run-id prior --evidence "$out/must-not-save.json" --format json > "$out/tampered-rejected.json"
rc=$?
set -e
test "$rc" = 2; test ! -e "$out/must-not-save.json"
test -z "$(find "$WOWDI_UADIE_CGROUP" -maxdepth 1 -name 'wowdi-*' -print)"
