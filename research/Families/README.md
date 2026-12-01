# Problem families (phase 5, research)

Specialised strategies for problem families beyond capacitated lot sizing, each with an **independent exact verifier**
and, where one exists, a **valid lower bound**. Build, verify, solve and prove are separate steps; outcomes are
classified only from verified facts into seven classes (`Evidence.cs`): Invalid, ToleranceFeasible, ExactFeasible,
CertifiedGap, ProvenOptimal, ProvenInfeasible, NoSolutionWithinResources. Engine statuses and engine bounds are
recorded as claims, never as evidence.

| Family | Strategy | Verifier | Bound | Equal-budget baseline |
|---|---|---|---|---|
| Permutation flow shop (Taillard) | NEH + Iterated Greedy (Ruiz & Stützle 2007), Taillard O(nm) insertion | permutation + makespan recursion, Int64 | Taillard machine/job bound (checked ≤ brute-force optimum on 600 instances) | CP-SAT permutation model (shared order literals), and CP-SAT warm-started with IG |
| VRP with time windows (Solomon) | ALNS (Ropke & Pisinger 2006) | coverage, capacity, time windows, vehicles; distances recomputed exactly | none yet (reference optima only reported as a gap, never as proof) | OR-Tools Routing, parallel cheapest insertion + GLS |

Taillard instances are regenerated with Taillard's published generator and seeds; the computed lower bound matches the
published one exactly on 48/50 instances (validation of the generator). Solomon data: SINTEF `solomon-100.zip`
(not committed; SHA-256 recorded in the evidence). Distances use the one-decimal truncated convention, computed with
an exact integer square root.

Run: `dotnet run --project research/Families/Bench -c Release -- flowshop <taN|class|all> <seconds> <seed>` or
`-- solomon <file> <seconds> <seed>`.
