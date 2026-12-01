# Private industrial convergence — phase 1
A: UADIE 9069e54ead6fa0764ce726e443f3230a4952586d.
B: algorithm-1 b1b4ec51b356968ec347935e05e19fd420f7f068, detached reference clone, remote removed.
C: isolated candidate; no production promotion. No publication, issues, PRs, Drive, or external research service.
Source reference files linked via ReferenceRoot (override with -p:ReferenceRoot=/path/to/pinned/clone). Restore config has no package sources.
No GEN20 access. Tests use only synthetic generated CLST seed 42 and audit seed 7281.
Build with .NET 10.0.115. Candidate source copies are intentionally not production UDIR replacements.

## Mathematical scope
For the generated CLST model: x integer in [0,M], stock nonnegative integer, y binary, zero initial inventory, stock balance, setup linking, capacity rows, all demands and costs nonnegative; total demand per product < M. No backlog, no mandatory terminal stock, no extra constraints. Relax only shared capacity rows a*x+b*y <= C, use lambda >= 0; for every feasible original x, cost + lambda*(usage-C) <= cost. Minimizing independently by product gives a lower bound. All multiplier components are integer numerators with positive denominator. Round the final bound upward only because this source objective is integral. For any feasible plan, cost >= rounded lower bound.

For each product, remove excess terminal production without increasing nonnegative costs. With a fixed set of setup periods, assign each demand to a cheapest available production period in its prefix, choosing the latest on ties. Delivered unit price differences of two available periods are independent of delivery date (same subsequent holding costs). Thus chosen supplying periods never move backward as time increases. Used setup periods have contiguous demand intervals and zero incoming stock before the next used setup. Setup cost nonnegative permits removing unused setups; M exceeds total demand so each lot fits. This proves an optimal interval plan exists for the relaxed subproblem under this exact profile. Outside the profile the proof is not applied.
Let d_j be demand, u_i the scaled unit price, h_k scaled holding costs. Extending a lot starting at i to serve period j adds d_j*(u_i+sum_{k=i}^{j-1} h_k), plus setup once iff cumulative demand positive. Forward DAG recurrence over all i<j yields the exact subproblem optimum with O(T²) arithmetic operations and O(T) DP memory. The original producer has an extra inner holding loop, giving O(T³) arithmetic operations. IndependentBound uses a separate forward recurrence, BigInteger and no producer arc logic. Bit complexity depends on operand lengths. Total replay work O(P*T² + P*R*T), excluding source generation; it stores source arrays and a single product DP, not a full proof DAG. The original search remains unchanged except exposing multipliers in a local replay copy. The checker does not prove general MIP optimality.
The standalone verifier does not link the search producer or SparseVerifier. It independently regenerates the pinned source, requires a separately supplied canonical SHA-256 identity, rechecks the bound from saved multipliers, reconstructs plan from flags, and verifies production/stock/capacity and objective. Identity is specific to deterministic source generator and runtime; it is not a parser for external MPS models.

## Bound correction scope
Given minimization form s*c, for all feasible x in a proven encompassing box, sum y_i*b_i + sum min residual_j*x_j + offset is a lower bound. A box supplied by an untrusted caller is only admitted if each finite endpoint is no tighter than a recomputed implied endpoint. The implication computation is inherited from B, not independently verified on all profiles; finite oracle is a limited check, not a general proof of implementation. Integer-rounded implied bounds apply to MILP, not the continuous LP relaxation. Mutable model arrays and independently checkable implication certificates remain open.
Q candidate enforces normalization and bit bounds on integer fast-path results; default value maps to canonical zero. Token/scale admission limits deliberately refuse out-of-profile inputs. No adaptive Int64/Int128 rational optimization is claimed.
MPS candidate rejects selected ambiguous/malformed syntax; it is a fail-closed partial free-format profile, not a fully qualified independent MPS parser. Still open: fixed format, marker defaults, ordering, all bound combinations, objective-row selection, independent source parser, full external corpus. Do not promote.
 
## Reproduction
Run from this directory, with DOTNET_CLI_TELEMETRY_OPTOUT=1. 
- dotnet run --project Audit.csproj -c Release --configfile NuGet.Config (expected 10 targeted failures; historical shell masked exit only to capture output)
- dotnet run --project Candidate.csproj -c Release --configfile NuGet.Config
- dotnet run --project Extended.csproj -c Release --configfile NuGet.Config
- dotnet build replay/Replay.csproj -c Release --configfile NuGet.Config
- dotnet build verify/Verify.csproj -c Release --configfile NuGet.Config
- dotnet replay/bin/Release/net10.0/Replay.dll 555 fresh.certificate.json (5555, 55555 for larger tests; use fresh paths)
- dotnet verify/bin/Release/net10.0/Verify.dll --source 555
- dotnet verify/bin/Release/net10.0/Verify.dll fresh.certificate.json EXPECTED_SOURCE_SHA256
Do not overwrite recorded raw logs. All compared result values are exact; timings from shared host are illustrative, not a statistical or fair A/B/C comparison. Larger replay run constrained by systemd scope CPUQuota=100%, MemoryMax=1500M and timeout 180s; no equivalent hard scope in the small smoke tests. No external solver benchmarks were run in this phase.
