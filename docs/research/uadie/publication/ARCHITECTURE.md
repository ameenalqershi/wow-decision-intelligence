# Architecture and mathematical contract

## Execution architecture (research composition)

```mermaid
flowchart TD
 S[Typed source model / MPS] --> A[Strict admission and immutable identity]
 A --> D[Discover structural and arithmetic properties]
 D --> E{Exact route applicable?}
 E -->|Flow or assignment| F[Certified flow / Hungarian / laminar]
 E -->|Equality and divisibility| G[Affine elimination / modular conflict]
 E -->|Optional GAP| H[Feasible incumbent and certified bounds]
 E -->|No specialized route| N[Native solver / established fallback]
 H --> I[Verified revision transport]
 I --> J{Gap and budget admit DP?}
 J -->|Yes| K[Exact capacity-vector DP]
 J -->|No| L[Bounded search / suffix decomposition]
 F --> V[Independent source verifier]
 G --> V
 K --> V
 L --> V
 N --> V
 V --> P[Evidence encoding and verified checkpoint]
 P --> R[Actual assurance and decision interval]
```

This diagram describes the research portfolio, not a single deployed pipeline.
MatrixDispatcher retains its existing conservative defaults; experimental
routes are independently callable and selected only in qualified harnesses.

## Strict model and assurance

IntegralMatrix represents bounded integer domains, exact integral objective and
rows L <= A*x <= U, with explicit min/max and offset. Admission checks limits
and shape; source digest binds all certificates. Native solver reports are not
equated with independent mathematical proof. A verified witness gives a feasible
bound, and a sound opposite bound encloses the optimum. Equality certifies
optimality. Unsupported input, exhausted search or verifier deadline is not
infeasibility.

## Mathematical routes and implementation

| Capability | Source | Independent verification / limitation |
|---|---|---|
| Structural search, quota, parity, incremental reuse | research/AlgorithmDiscoveryLab | Exhaustive small models and held-out studies; supported structures only |
| Flow, assignment, laminar families | CertifiedSparseFlow.cs, CertifiedAssignment.cs, GeneralFlow.cs, LaminarReduction.cs | Residual optimality/cut, assignment dual, flow replay |
| Unified admission and dispatch | MatrixUnified.cs, MatrixReference.cs | Exact source projection, witness and assurance; native fallback |
| Affine relationships, side substitution, compact evidence | MatrixAffine*.cs | Reversible integer row operations; exact BigInteger replay, bounded enumeration |
| Modular, prime-power, pair contradictions | MatrixModular.cs, MatrixDivisibility.cs, MatrixPairConflict.cs | Integer row-combination divisibility; absence of conflict is not feasibility |
| GAP bounds, primal and reduction | GapBound.cs, GapCapacityBound.cs, GapLpBound.cs, GapPrimal.cs, GapReducedCost.cs, GapPhysicalReduction.cs | Exact source bound and strict exclusion; LP and native qualifications documented |
| Certified search and component reuse | GapCertifiedTree.cs, GapHybridDfs.cs, GapResidualDag.cs, GapComponentTree.cs | Full partition coverage, exact terminal bounds; optional challengers |
| Exact residual capacity DP | GapCapacityDp.cs, GapDpTree.cs | Backward producer; independent forward exact-used-capacity oracle |
| Revision and owned evidence | GapRevisionTransport.cs, GapReplaySession.cs, MatrixEvidenceRepository.cs | Source-bound monotone transport, exact verification; cooperative local storage only |
| Deadline and checkpoint | GapDpQualification.cs, GapColdDeadlineReplay.cs, GapAnytimeCheckpoint.cs | Parent monotonic deadline, independent replay, atomic file rename; not power-loss/hard-real-time guarantee |
| MPS import | WeightedMps.cs, GapMpsControl.cs | Explicit objective sense; strict unsupported-input rejection |

Paths in the table are relative to reviews/wide-native-quotient unless otherwise noted.

### Residual capacity recurrence

For optional assignments with nonnegative integer loads and profits, each task
can be skipped or placed in at most one resource. For residual capacity vector c:

```text
S = product(C_i + 1)
F(t,c) = 0
F(j,c) = max(F(j+1,c), p_ij + F(j+1,c-a_ij e_i) for eligible i)
```

This partitions feasible suffix assignments by the next task's choice. Induction
proves optimality; the producer stores a choice and lifts the witness. A separate
forward recurrence over exact used capacities recomputes the objective from source.
Time O(t*S*(r+1)); memory O(t*S+S+n) for producer, O(S+n) for oracle.
This is pseudopolynomial, not a polynomial-time general GAP algorithm.
Gate: S <=400000, transitions <=40000000, estimated primary arrays <=48 MiB,
r<=8, t<=64. Branch DP separately capped. Additional constraints, negative
loads/profits, mandatory tasks, and unsupported objective grammar abstain.

### Revision and deadline

```mermaid
sequenceDiagram
 participant C as Coordinator
 participant W as Worker
 participant V as Independent verifier
 participant E as Evidence store
 C->>W: Spawn (outer 1000 ms starts)
 W-->>C: ready
 C->>W: go remaining grant
 W->>V: Fresh feasible witness (old witness checked separately)
 V->>E: Verified initial interval
 E-->>C: Timely saved receipt
 W->>W: Transport bound or choose bounded exact DP/search
 W->>V: Candidate certificate and original source
 V->>E: Verified stronger interval
 E-->>C: Timely saved receipt
 W-->>C: done
 Note over C,E: Keep strongest timely verified result; record overruns independently
```

Independent validity of transported bound is separate from old assignment
feasibility. The cold calibrated DP policy estimates producer
15+slots/150000 ms, verifier 15+slots/100000 ms, save 30 ms, within measured
116280 states and 11628000 slots. These are heuristics, not certified upper time
bounds. Both old 50k and calibrated policies are explicit experimental opt-ins;
external deadline and cancellation remain authoritative.

### Proof lifecycle

```mermaid
stateDiagram-v2
 [*] --> Admitted
 Admitted --> Feasible: verified witness
 Feasible --> Bounded: verified opposite bound
 Bounded --> ProvenOptimal: exact equal bounds
 Admitted --> ProvenInfeasible: verified contradiction
 Bounded --> Partial: deadline or search limit
 Admitted --> Unknown: no timely verified result
 ProvenOptimal --> Persisted
 ProvenInfeasible --> Persisted
 Partial --> Persisted
```

Proofs are immutable source-bound mathematical evidence in the stated trust
model; compact encoding cannot replace replay. Production tenant isolation,
untrusted packet limits across all formats, authentication, storage durability
and operational performance remain separate qualification requirements.
