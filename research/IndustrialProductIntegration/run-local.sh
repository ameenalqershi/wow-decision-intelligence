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
# Must run under a freshly delegated service with separate supervisor subgroup.
self="/sys/fs/cgroup$(cut -d: -f3 /proc/self/cgroup)"
test "$(basename "$self")" = supervisor
export WOWDI_UADIE_CGROUP="$(dirname "$self")"
printf '+cpu +memory +pids' > "$WOWDI_UADIE_CGROUP/cgroup.subtree_control"
cli="$p/apps/Cli/bin/Release/net10.0/wowdi.dll"
run(){ "$WOWDI_UADIE_DOTNET" "$cli" "$@"; }
out="${1:-$d/e2e}"
mkdir "$out"
run solve "$d/fixtures/factory.udir.json" --evidence "$out/factory.evidence.json" --solver uadie-factory --run-id factory-run --time-limit 30 --memory-limit 256 --format json >"$out/solve.json" || { cat "$out/solve.json"; exit 1; }
cat "$out/solve.json"
run decision verify "$d/fixtures/factory.udir.json" --evidence "$out/factory.evidence.json" --run-id factory-run --format json >"$out/verify.json" || { cat "$out/verify.json"; exit 1; }
cat "$out/verify.json"
node -e 'const fs=require("fs"),a=JSON.parse(fs.readFileSync(process.argv[1])).payload.fields,b=JSON.parse(fs.readFileSync(process.argv[2])).payload.fields;if(a.status!=="Optimal"||b.status!=="Optimal"||a.objective!=="151"||a.bound!==a.objective||a.evidenceSha256!==b.evidenceSha256||a.cleanupConfirmed!=="true"||b.cleanupConfirmed!=="true"||a.workersStarted!=="2"||b.workersStarted!=="1")process.exit(1)' "$out/solve.json" "$out/verify.json"
test -z "$(find "$WOWDI_UADIE_CGROUP" -maxdepth 1 -name 'wowdi-*' -print)"
