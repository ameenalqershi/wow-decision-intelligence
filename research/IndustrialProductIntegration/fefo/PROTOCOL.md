# Certified FEFO preference (#265)

## Mathematical and source contract
The explicit `min-fefo` goal minimizes the exact rational sum
`sum_(o,l) x[o,l] * p[o] * w[unit(o)] * (expiry[l] - deliveryDay[o])`.
Here `x` is the original canonical-unit allocation, `p` is the positive order priority (default 1), and `w` is the positive score per canonical quantity unit (default 1 for homogeneous units only). A fixed-lot order contributes the corresponding constant. The objective unit is unit-days, priority-unit-days, or score-days, depending on the declared policy. Scoring weights are not physical conversions. The named source is supplied by the data owner and bound to the source bytes; it is not an independently authenticated approval.

Allocation is continuous, nonnegative, bounded by order quantity, conserves material per item/unit/site/day/lot, and satisfies full order demand. Expiry on delivery day is allowed by the existing inclusive contract. Explicit eligible or fixed lots must match item, unit, date and quality. The existing site-specific material balance prevents allocating from another site without a valid transfer. Explicit quality status is all-or-none across lots: released, quarantined or rejected; blocked lots cannot be selected for delivery or consumed as production inputs. Legacy sources with no statuses retain their prior eligibility contract. Contradictory eligibility is rejected rather than silently removed. Capacity, budget, impact and activity-integrality constraints remain intact. Cash cost is reported separately.

This is a globally optimized, explicitly selected weighted expiry preference, not a strict lexicographic/chronological FEFO rule, a waste quantity objective, FIFO or a cost tie-breaker. Equal objective ties are unrestricted. Optional delivery, cross-unit sums without a declared scoring policy, incomplete or nonpositive weights and unsupported specialized certificates are rejected. The existing monetary readiness contract still applies.

## Fields and ERP mapping

| Field | Scope | Admission |
|---|---|---|
| orders[].fefoPriority | order / ERP orders column or constant | positive exact rational, optional |
| lots[].qualityStatus | batch / ERP lots column or constant | all-or-none; released, quarantined, rejected |
| fefoScoring.source | study / ERP manifest | nonblank declared policy reference |
| fefoScoring.unitWeights | study / ERP manifest | positive exact rational factors for exactly the canonical order units |

Existing optional-null fields are omitted on serialization, preserving legacy sources. ERP mapping binds raw file and manifest hashes; priority is dimensionless and scoring is expressed in normalized units. Scenario comparison rejects changes to the scoring policy, shared-order priorities and unweighted quantity units.

## Flow

```mermaid
flowchart TD
 A[ERP or original study] --> B[Admission: identity, quality, dates, units, priorities]
 B --> C[Exact allocation coefficients and site-lot balances]
 C --> D[Governed native candidate solve]
 D --> E[Independent rational objective, feasibility and lower bound]
 E --> F{Exact bound matches objective?}
 F -->|Yes| G[ProvenOptimal]
 F -->|No| H[CertifiedGap or Unknown]
 G --> I[Original-unit lot report and evidence archive/replay]
 H --> I
```

The independent verifier reconstructs the objective and lower bound from original source quantities, priorities, unit weights and expiry dates. Infeasibility excludes objective coefficients and constants. Only verified equality grants ProvenOptimal.

## Reproduction
Build CLI, run CLI tests (including IndustrialMultiLotTests and IndustrialMappedErpTests), Verification.Evidence and Traceability. Run qualify.sh for solve/verify/report/archive/replay and qualify-scale.sh for synthetic multi-site competing-order models with exhaustive per-group oracle. Scale groups are independent; the result is not a performance claim for dense coupled or real factory models. Current lot-trace admission limits: 2048 lots, orders and activities each and 65536 allocation arcs. The weighted soft preference is the selected scope of #265; strict FEFO, live quality events, real factory qualification and wider scale limits require separate qualification.
