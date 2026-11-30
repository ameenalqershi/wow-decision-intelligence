#!/bin/bash
set -eu
umask 077
p=$(cd "$(dirname "$0")/../../.." && pwd)
sample="$p/samples/IndustrialPlanning"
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
run(){ dotnet "$cli" "$@" --format json; }
common=(--governed --trusted-tenant demo --execution-id qualified --memory-limit 256 --seconds 30)
check(){ node -e 'let f=require("fs"),x=JSON.parse(JSON.parse(f.readFileSync(process.argv[1])).payload.fields.details);for(let i=2;i<process.argv.length;i+=2)if(String(x[process.argv[i]])!==process.argv[i+1])throw Error(process.argv[i]+": "+x[process.argv[i]]);console.log(JSON.stringify({case:process.argv[1],status:x.status,termination:x.termination,elapsedMs:x.elapsedMs,peak:x.workerPeakBytes,proofBytes:x.proofBytes,workers:x.workersStarted,result:x.result?.objective,margin:x.result?.contradictionMargin}))' "$@"; }
expected(){ local n=$1 c=$2;shift 2;set +e;run "$@" >"$out/$n.json" 2>"$out/$n.stderr";local rc=$?;set -e;if [ "$rc" != "$c" ];then cat "$out/$n.json" "$out/$n.stderr";echo "$n exit=$rc expected=$c";exit 1;fi; }
expected solve 0 study solve "$sample/factory.json" --evidence "$out/base.proof.json" "${common[@]}"
check "$out/solve.json" status ProvenOptimal saved true cleanupConfirmed true workersStarted 2
expected verify 0 study verify "$sample/factory.json" --evidence "$out/base.proof.json" "${common[@]}"
check "$out/verify.json" status ProvenOptimal saved false cleanupConfirmed true workersStarted 1
run study scenario "$sample/factory.json" --changes "$sample/scenarios/combined-outage.json" --output "$out/combined.json" >"$out/scenario.json"
expected infeasible 0 study solve "$out/combined.json" --evidence "$out/combined.proof.json" "${common[@]}"
check "$out/infeasible.json" status ProvenInfeasible saved true cleanupConfirmed true workersStarted 2
expected wrong-source 4 study verify "$out/combined.json" --evidence "$out/base.proof.json" "${common[@]}"
check "$out/wrong-source.json" status Rejected saved false cleanupConfirmed true
expected timeout 5 study solve "$sample/factory.json" --evidence "$out/timeout.proof.json" --governed --trusted-tenant demo --execution-id timeout --memory-limit 256 --seconds 1
check "$out/timeout.json" status Unknown termination Timeout saved false cleanupConfirmed true
test ! -e "$out/timeout.proof.json"
expected wrong-tenant 2 study solve "$sample/factory.json" --evidence "$out/wrong-tenant.proof.json" --governed --trusted-tenant other --execution-id wrong
check "$out/wrong-tenant.json" status Rejected workersStarted 0
export WOWDI_UADIE_ENABLED=false
expected disabled 3 study solve "$sample/factory.json" --evidence "$out/disabled.proof.json" "${common[@]}"
check "$out/disabled.json" status Unsupported workersStarted 0 saved false
export WOWDI_UADIE_ENABLED=true
expected missing-data 3 study solve-erp "$sample/erp/mapping.json" --evidence "$out/none.proof.json" "${common[@]}"
check "$out/missing-data.json" status NeedsData saved false
test ! -e "$out/none.proof.json"
test -z "$(find "$WOWDI_UADIE_CGROUP" -maxdepth 1 -name 'wowdi-*' -print)"
for stage in solve verify; do
 dotnet "$p/research/IndustrialProductIntegration/governed-industrial/harness/bin/Release/net10.0/GovernedHarness.dll" "$sample/factory.json" "$out/cancel-$stage.proof.json" "$stage" > "$out/cancel-$stage.json"
 cat "$out/cancel-$stage.json"
done
# Explicitly malformed evidence and exact gap witness.
printf '{"schema":"wowdi.industrial-evidence/1"}' > "$out/incomplete.proof.json"
expected incomplete 4 study verify "$sample/factory.json" --evidence "$out/incomplete.proof.json" "${common[@]}"
check "$out/incomplete.json" status Rejected saved false
cat > "$out/integer.source.json" <<'JSON'
{"schema":"wowdi.industrial-planning/1","tenantId":"demo","modelId":"integer-gap","revisionId":"r1","currency":"USD","orders":[{"id":"O","item":"part","unit":"ea","day":"2026-11-02","quantity":"3"}],"planning":{"activities":[{"id":"pack","kind":"purchase","day":"2026-11-02","maximum":"2","integer":true,"flows":[{"item":"part","unit":"ea","day":"2026-11-02","amount":"2"}],"costs":{"raw":"1"}},{"id":"each","kind":"purchase","day":"2026-11-02","maximum":"3","flows":[{"item":"part","unit":"ea","day":"2026-11-02","amount":"1"}],"costs":{"raw":"3"}}]}}
JSON
expected gap 0 study solve "$out/integer.source.json" --evidence "$out/gap.proof.json" "${common[@]}"
check "$out/gap.json" status ProvenOptimal saved true cleanupConfirmed true
expected gap-replay 0 study verify "$out/integer.source.json" --evidence "$out/gap.proof.json" "${common[@]}"
check "$out/gap-replay.json" status ProvenOptimal saved false
# Exercise annual ERP via actual worker cap; imports remain outside the worker scope.
generator="$p/research/IndustrialProductIntegration/industrial-source-qualification/generate-annual.mjs"
for mode in independent coupled; do
 node "$generator" "$out/$mode-erp" "$mode" > "$out/$mode.expected.json"
 run study import-erp "$out/$mode-erp/mapping.json" --output "$out/$mode.source.json" > "$out/$mode.import.json"
 expected "$mode-solve" 0 study solve "$out/$mode.source.json" --evidence "$out/$mode.proof.json" "${common[@]}"
 check "$out/$mode-solve.json" status ProvenOptimal saved true cleanupConfirmed true workersStarted 2
 expected "$mode-verify" 0 study verify "$out/$mode.source.json" --evidence "$out/$mode.proof.json" "${common[@]}"
 check "$out/$mode-verify.json" status ProvenOptimal saved false cleanupConfirmed true workersStarted 1
done
# Controlled low-cap run on annual independent workload. If it fits, it is a success, not an OOM claim.
set +e
run study solve "$out/independent.source.json" --evidence "$out/low-memory.proof.json" --governed --trusted-tenant demo --execution-id low-memory --memory-limit 64 --seconds 30 > "$out/low-memory.json"
rc=$?
set -e
node -e 'let f=require("fs"),p=process.argv[1],x=JSON.parse(JSON.parse(f.readFileSync(p+"/low-memory.json")).payload.fields.details);if(x.cleanupConfirmed!==true)process.exit(1);if(x.status==="Unknown"){if(x.saved||f.existsSync(p+"/low-memory.proof.json"))process.exit(1);}else if(x.status!=="ProvenOptimal"||!x.saved)process.exit(1);console.log(JSON.stringify({case:"low-memory",exit:process.argv[2],status:x.status,termination:x.termination,diagnostic:x.diagnostic,peak:x.workerPeakBytes,saved:x.saved}));' "$out" "$rc"
test -z "$(find "$WOWDI_UADIE_CGROUP" -maxdepth 1 -name 'wowdi-*' -print)"
