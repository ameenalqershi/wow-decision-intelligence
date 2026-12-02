# Security review of the worker path (phase 8)

Scope: the standalone engine's supervisor, its worker processes, the files they exchange and the stored evidence.
Research code, synthetic data only; nothing is connected to production.

## Trust model
| Component | Trusted? | Why |
|---|---|---|
| Supervisor (request intake, verification, evidence) | yes | small, managed code; holds the evidence key |
| Worker process (model building, native solvers HiGHS / OR-Tools, our heuristics) | **no** | native code on untrusted input; may crash, hang, lie or be compromised |
| Worker output (envelope, journal, artifacts) | no | re-verified exactly by the supervisor before any use |
| Request data | no (validated) | manifest + strict schema + range/outlier checks; never repaired |

Consequences implemented: identity of every envelope checked; every plan re-verified (objective must match, bound must
not exceed it); journal lines carry SHA-256 and are re-verified; liquidity re-checked by an independent cash-flow
verifier; a worker can never extend its own budget; the request id is single-use.

## Isolation (Linux, supervisor as root on a systemd host — "linux-sandbox")
Each worker is a transient systemd service: cgroup v2 `MemoryMax` (no swap), `TasksMax`, `CPUQuota`, `RuntimeMaxSec`;
`PrivateNetwork`, `NoNewPrivileges`, `ProtectSystem=strict`, `PrivateDevices`, `ProtectKernelTunables`,
`ProtectControlGroups`, `RestrictSUIDSGID`; `/root /home /opt /srv /mnt /media /tmp /var/tmp` replaced by empty read-only
tmpfs; only the worker binaries (read-only) and its own request directory (read-write) are mounted.
Tested (`IsolationTests`, fault `escape`): the worker cannot read the evidence key, cannot see other requests or other
projects, cannot write outside its directory, has no network. Kernel enforces memory (OOM kill inside the unit) and
process count (fork bomb contained). Kill = SIGKILL to the whole cgroup.

## Fallback isolation ("process" mode: non-root Linux, Windows)
Linux: RSS of the process tree polled every 50 ms + .NET GC heap limit (a very fast native allocation can overshoot
before the kill), process-tree kill. Windows: Job Object with job memory limit, active-process limit and kill-on-close.
**No filesystem or network isolation in this mode** — the worker runs with the supervisor's rights. For a real pilot
the supervisor must run in the sandbox mode (requirement before any real data).

## Evidence integrity
SHA-256 manifests detect accidental corruption only (an attacker can recompute them). The manifest is therefore signed
with HMAC-SHA256 under a 256-bit key held by the supervisor (`%APPDATA%/wowdi-engine/evidence.key`, mode 0600, invisible
to sandboxed workers). `wowdi-engine verify-evidence <dir>` checks signature, every hash and unlisted files. Limits: a
symmetric key proves integrity to the key holder only (not to third parties); key rotation and an external timestamp
/ append-only log are future work.

## Residual risks
1. Process mode has no filesystem/network isolation (see above).
2. Disk quota is polled (a burst can exceed it briefly before the kill); a quota'd filesystem per request is future work.
3. The evidence key is a local file; whoever has root on the host can forge evidence.
4. Workers share the supervisor's user in process mode; a dedicated unprivileged user is future work.
