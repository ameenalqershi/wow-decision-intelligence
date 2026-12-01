#!/usr/bin/env bash
set -eu
umask 077
p=$(cd "$(dirname "$0")/../.." && pwd)
cd "$p"
d="$p/research/IndustrialProductIntegration"
export WOWDI_UADIE_ENABLED=true
export WOWDI_UADIE_DOTNET=/usr/bin/dotnet
export WOWDI_UADIE_BOOTSTRAP="$p/src/Runtime.WorkerBootstrap/bin/Release/net10.0/WowDi.Runtime.WorkerBootstrap.dll"
export WOWDI_UADIE_WORKER="$p/apps/Uadie.Worker/bin/Release/net10.0/WowDi.Uadie.Worker.dll"
self="/sys/fs/cgroup$(cut -d: -f3 /proc/self/cgroup)"
test "$(basename "$self")" = supervisor
export WOWDI_UADIE_CGROUP="$(dirname "$self")"
printf '+cpu +memory +pids' > "$WOWDI_UADIE_CGROUP/cgroup.subtree_control"
out="$1"; mkdir "$out"
cli="$p/apps/Cli/bin/Release/net10.0/wowdi.dll"
run(){ /usr/bin/dotnet "$cli" "$@"; }
check(){ node -e 'let x=JSON.parse(require("fs").readFileSync(process.argv[1])).payload.fields; for(let i=2;i<process.argv.length;i+=2)if(String(x[process.argv[i]])!==process.argv[i+1])throw Error(process.argv[i]+": "+x[process.argv[i]]); console.log(process.argv[1],x.status,x.termination,x.diagnostic)' "$@"; }
expected(){ local name=$1 code=$2; shift 2; set +e; run "$@" --format json >"$out/$name.json" 2>"$out/$name.stderr"; local rc=$?; set -e; if [ "$rc" != "$code" ]; then cat "$out/$name.json" "$out/$name.stderr"; echo "$name exit=$rc expected=$code"; exit 1; fi; }
expected solve 0 solve "$d/fixtures/factory.udir.json" --evidence "$out/factory.evidence.json" --run-id factory-run --solver uadie-factory --time-limit 30 --memory-limit 256
check "$out/solve.json" status Optimal objective 151 bound 151 relativeGap 0 cleanupConfirmed true saved true workersStarted 2
expected verify 0 decision verify "$d/fixtures/factory.udir.json" --evidence "$out/factory.evidence.json" --run-id factory-run
check "$out/verify.json" status Optimal objective 151 verified true cleanupConfirmed true workersStarted 1
expected infeasible 0 solve "$d/fixtures/infeasible.udir.json" --evidence "$out/infeasible.evidence.json" --run-id infeasible
check "$out/infeasible.json" status Infeasible objective null bound null verified true
expected changed 0 solve "$d/fixtures/changed.udir.json" --evidence "$out/changed.evidence.json" --run-id changed
check "$out/changed.json" status Optimal verified true
expected dry 0 solve "$d/fixtures/factory.udir.json" --evidence "$out/dry.evidence.json" --dry-run
check "$out/dry.json" status Planned workersStarted 0 saved false
test ! -e "$out/dry.evidence.json"
for f in changed unit direction revision; do
 expected "wrong-$f" 4 decision verify "$d/fixtures/$f.udir.json" --evidence "$out/factory.evidence.json" --run-id factory-run
 check "$out/wrong-$f.json" status Rejected verified false
done
expected wrong-run 4 decision verify "$d/fixtures/factory.udir.json" --evidence "$out/factory.evidence.json" --run-id another-run
check "$out/wrong-run.json" status Rejected verified false
node -e 'const fs=require("fs");let a=JSON.parse(fs.readFileSync(process.argv[1]));a.proof="";fs.writeFileSync(process.argv[2],JSON.stringify(a));' "$out/factory.evidence.json" "$out/incomplete.evidence.json"
expected missing-proof 4 decision verify "$d/fixtures/factory.udir.json" --evidence "$out/incomplete.evidence.json" --run-id factory-run
check "$out/missing-proof.json" status Rejected verified false
expected precision 2 solve "$d/fixtures/precision.udir.json" --evidence "$out/precision.evidence.json" --run-id precision
check "$out/precision.json" status Rejected workersStarted 0
test ! -e "$out/precision.evidence.json"
export WOWDI_UADIE_ENABLED=false
expected disabled 3 solve "$d/fixtures/factory.udir.json" --evidence "$out/disabled.evidence.json"
check "$out/disabled.json" status Unsupported workersStarted 0 diagnostic plan.optIn
export WOWDI_UADIE_ENABLED=true
expected timeout 5 solve "$d/fixtures/factory.udir.json" --evidence "$out/timeout.evidence.json" --time-limit 1
check "$out/timeout.json" termination Timeout saved false cleanupConfirmed true
test ! -e "$out/timeout.evidence.json"
for stage in solve verify; do
 /usr/bin/dotnet "$d/harness/bin/Release/net10.0/IntegrationHarness.dll" cancel "$d/fixtures/factory.udir.json" "$out/cancel-$stage.evidence.json" "$stage" >"$out/cancel-$stage.json"
 cat "$out/cancel-$stage.json"
done
test -z "$(find "$WOWDI_UADIE_CGROUP" -maxdepth 1 -name 'wowdi-*' -print)"
cat "$WOWDI_UADIE_CGROUP/memory.peak" > "$out/service-memory-peak.txt"
expected explain 0 decision explain "$d/fixtures/factory.udir.json" --evidence "$out/factory.evidence.json" --run-id factory-run
check "$out/explain.json" status Optimal evidenceStrength IndependentExactProof
expected inspect 0 evidence inspect "$d/fixtures/factory.udir.json" --evidence "$out/factory.evidence.json" --run-id factory-run
check "$out/inspect.json" status Optimal verified true
mkdir "$out/fresh-workspace"
expected export 0 evidence export "$d/fixtures/factory.udir.json" --evidence "$out/factory.evidence.json" --output "$out/fresh-workspace/export.json" --run-id factory-run
check "$out/export.json" status Optimal saved true
expected export-replay 0 decision verify "$d/fixtures/factory.udir.json" --evidence "$out/fresh-workspace/export.json" --run-id factory-run
check "$out/export-replay.json" status Optimal objective 151 verified true
expected invalid-export 4 evidence export "$d/fixtures/changed.udir.json" --evidence "$out/factory.evidence.json" --output "$out/must-not-export.json" --run-id factory-run
test ! -e "$out/must-not-export.json"
check "$out/timeout.json" diagnostic worker.timeout
run solve "$d/fixtures/factory.udir.json" --evidence "$out/unused-csv.json" --dry-run --format csv > "$out/dry.csv"
run --help >"$out/help.txt"
run solve --help >"$out/solve-help.txt"
test -z "$(find "$WOWDI_UADIE_CGROUP" -maxdepth 1 -name 'wowdi-*' -print)"
cat "$WOWDI_UADIE_CGROUP/memory.peak" > "$out/service-memory-peak.txt"
