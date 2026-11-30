#!/bin/bash
set -eu
cd "$(cat /root/uadie-private-current-path)"
p="$PWD"
export WOWDI_TEST_DOTNET=/usr/bin/dotnet
export WOWDI_TEST_BOOTSTRAP="$p/src/Runtime.WorkerBootstrap/bin/Release/net10.0/WowDi.Runtime.WorkerBootstrap.dll"
export WOWDI_TEST_FIXTURE="$(find "$p/tests/Runtime.Governance.Fixture/bin/Release/net10.0" -maxdepth 1 -name '*Fixture.dll' -print -quit)"
test -f "$WOWDI_TEST_FIXTURE"
self="/sys/fs/cgroup$(cut -d: -f3 /proc/self/cgroup)"
test "$(basename "$self")" = supervisor
export WOWDI_TEST_CGROUP_ROOT="$(dirname "$self")"
printf '+cpu +memory +pids' > "$WOWDI_TEST_CGROUP_ROOT/cgroup.subtree_control"
dotnet test tests/Runtime.Governance/WowDi.Runtime.Governance.Tests.csproj -c Release --no-build --no-restore
test -z "$(find "$WOWDI_TEST_CGROUP_ROOT" -maxdepth 1 -name 'wowdi-*' -print)"
