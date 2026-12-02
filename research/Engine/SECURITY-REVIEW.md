# Security review of the standalone engine (second review, phase 9)

Scope: supervisor, isolation broker, worker processes, files they exchange, stored evidence and its log. Research code,
synthetic data only; nothing is connected to production. First review: phase 8 (kept in git history, commit aa7fae0).

## Components and trust
| Component | Runs as | Trusted? | Notes |
|---|---|---|---|
| Isolation broker (Linux) | root | yes — the only privileged part | ~300 lines; fixed protocol; validates every field |
| Supervisor | ordinary user (broker mode) or root (direct sandbox) | yes, for decisions | re-verifies every worker result exactly; holds the evidence key |
| Worker (models, native solvers) | the supervisor's uid, no capabilities, sandboxed | **no** | untrusted: may crash, hang, lie, be compromised |
| Evidence verifier | anyone with the public keys | — | needs no secret |

## Threat model and what stops each threat
| Attacker | Can | Is stopped by | Not stopped |
|---|---|---|---|
| Compromised worker | run code in the sandbox | cgroup limits (memory, tasks, CPU, time), no network, no capabilities, read-only system, only its own request directory visible; supervisor re-verifies every claim; fingerprinted journals | denial of its own request (bounded by the budget) |
| Another local user | connect to the broker | peer credentials (SO_PEERCRED) allowlist; directories must belong to the caller; no symlinks; caps on limits; executable chosen by the broker | — |
| Unauthorised user with file access to the store | edit/delete decisions or the log | ECDSA signature per decision, signed hash-chained log, anchor outside the store | an attacker who also holds the active private key AND the anchor |
| Administrator / root | anything on the host | nothing on the same host: root can read the private key, replace binaries and rewrite anchor and log consistently | requires an external anchor (another system / Telegram / append-only storage) and a hardware/remote key — future work |
| Someone replacing the store by an older copy | roll back decisions | anchor (last sequence + hash) kept outside the store | rollback of store AND anchor together |
| Someone swapping model/data | reuse a plan or bound for other data | fingerprint (family + data + manifest) on every journal entry; bound certificates re-checked on the current data | — |

## Strict isolation
A request with `policy.requireIsolation=true` is refused (InputRejected, no worker started) when the supervisor has no
sandbox; the in-process engine refuses it too. There is no silent downgrade.

## Windows (reviewed separately)
Job Object: job memory limit, active-process limit, kill-on-close. **Not** a security boundary for the file system or the
network: a Windows worker runs with the supervisor's rights. Requests requiring isolation are therefore refused on Windows
(no sandbox → strict mode refuses). AppContainer / Windows Sandbox are future work.

## Tests (all through the engine itself)
Broker validation (path outside root, `..`, symlink, foreign owner, memory/cores/deadline caps, faults not allowed,
foreign unit, unknown op), peer authentication (root refused when only `nobody` is allowed), unprivileged supervisor
(`nobody`) deciding through the broker with a sandboxed worker also running as `nobody`, fault recovery in broker mode,
strict mode, compromised-worker probe (no key, no other requests, no other projects, no network, no writes outside),
evidence attacks (edit, delete, duplicate, truncate, rollback, swap, forged key), key rotation.

## Residual risks
1. Root on the host can forge evidence (key on disk, anchor local). Needs an external anchor and a protected key.
2. Process mode (non-Linux, or Linux without broker/root) has no file-system/network isolation; strict mode refuses.
3. Disk quota is polled (short bursts above the quota before the kill).
4. The broker itself is a privileged service: keep it small, reviewed, and its configuration root-owned.
