# FEFO preference (#265)

## Mathematical contract
The explicit `min-fefo` goal minimizes the exact rational sum of allocation quantity times remaining calendar days at delivery:
`sum_(o,l) x[o,l] * (expiry[l] - deliveryDay[o])`.
Allocation is continuous, nonnegative, bounded by order quantity, conserves material per item/unit/site/day/lot, and satisfies full order demand. Expiry on the delivery day is allowed by the existing inclusive admission contract. The explicit eligible-lot list is authoritative (quality exclusions must be reflected upstream). Capacity, budget, impact and activity-integrality constraints remain intact. Cost is reported separately, not a tie-breaker.
This is a globally optimized expiry preference, not a strict chronological/priority-ordered FEFO rule, a waste quantity objective or FIFO. Equal-expiry ties are unrestricted. Cross-unit sums without approved weights, optional delivery and unsupported specialized certificates are rejected. The existing monetary readiness contract still applies.
The independent verifier reconstructs the allocation objective and lower bound from original source quantities and expiry dates; infeasibility excludes the objective coefficient. Exact equality alone grants ProvenOptimal. Native candidates without a matching certified bound cannot claim optimality.

## Reproduction
Run the CLI tests including IndustrialMultiLotTests, the Verification.Evidence suite and Traceability. Use qualify.sh with a fresh output directory after building CLI. The protocol independently verifies, archives and replays a two-lot competition, recording objective, lower bound, source binding and resource use.
