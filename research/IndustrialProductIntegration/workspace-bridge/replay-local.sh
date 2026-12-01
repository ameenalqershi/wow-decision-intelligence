#!/bin/bash
set -eu
p=$(cd "$(dirname "$0")/../../.." && pwd)
d="$p/research/IndustrialProductIntegration/workspace-bridge/results/reopened"
export WOWDI_UADIE_ENABLED=true
export WOWDI_UADIE_DOTNET=/usr/bin/dotnet
export WOWDI_UADIE_BOOTSTRAP="$p/src/Runtime.WorkerBootstrap/bin/Release/net10.0/WowDi.Runtime.WorkerBootstrap.dll"
export WOWDI_UADIE_WORKER="$p/apps/Uadie.Worker/bin/Release/net10.0/WowDi.Uadie.Worker.dll"
self="/sys/fs/cgroup$(cut -d: -f3 /proc/self/cgroup)"
test "$(basename "$self")" = supervisor
export WOWDI_UADIE_CGROUP="$(dirname "$self")"
printf '+cpu +memory +pids' > "$WOWDI_UADIE_CGROUP/cgroup.subtree_control"
dotnet "$p/apps/Cli/bin/Release/net10.0/wowdi.dll" decision verify "$d/model.udir.json" --evidence "$d/evidence.json" --run-id factory --format json
test -z "$(find "$WOWDI_UADIE_CGROUP" -maxdepth 1 -name 'wowdi-*' -print)"
