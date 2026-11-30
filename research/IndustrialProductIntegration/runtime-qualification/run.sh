#!/bin/bash
# Only in a dedicated disposable systemd service, not an existing service's cgroup.
set -euo pipefail
relative=$(awk -F: '$1=="0" && $2=="" {print $3}' /proc/self/cgroup)
case "$relative" in /system.slice/run-*.service) ;; *) echo "Expected dedicated transient systemd service" >&2; exit 1;; esac
root="/sys/fs/cgroup$relative"
for controller in cpu memory pids; do grep -qw "$controller" "$root/cgroup.controllers"; done
mkdir "$root/host"
printf '%s\n' "$$" > "$root/host/cgroup.procs"
printf '+cpu +memory +pids\n' > "$root/cgroup.subtree_control"
dotnet="$WOWDI_TEST_DOTNET"
p="$PWD/research/IndustrialProductIntegration/runtime-qualification"
"$dotnet" "$p/bin/Release/net10.0/RuntimeAudit.dll" "$dotnet" "$PWD/src/Runtime.WorkerBootstrap/bin/Release/net10.0/WowDi.Runtime.WorkerBootstrap.dll" "$PWD/apps/Uadie.Worker/bin/Release/net10.0/WowDi.Uadie.Worker.dll" "$root" "$PWD/research/IndustrialProductIntegration/frozen-holdout-v7/frozen/evaluation-n6-0.json"
