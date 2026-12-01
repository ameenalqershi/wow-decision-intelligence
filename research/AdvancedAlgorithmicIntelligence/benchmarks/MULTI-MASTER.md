# AAI-R04-003 — quality and scale
Fixed seed 12012026. 1000 small 4–7 binary choice blocks with two overlapping weighted capacity rows, signed costs, min/max and offsets. Exhaustive original enumeration per model. Per run 873 stronger bounds, 127 unchanged, no weaker or invalid bounds; zero-only 90 feasible/optimal, new 1000 feasible, 257 proven optimal, 743 certified gaps. 3 final repeated runs PASS with same seed, 18 targeted checks/run (8 masters, decline 9, fractional arithmetic, invalid partitions, equality/lower/upper, impossible repair BoundOnly, candidate cap, cancellation). run1 exploratory 12 tests. No new independent random samples across runs.
Scale: two disjoint resource groups, each cap n/4, all chosen items cost -5, alternative 0, offset 7. Nonzero multiplier -5 on both, repair yields exact optimum. Constructed simple two-master family, not arbitrary overlapping industrial case.
|blocks|vars|rows|nnz|zero bound|new bound=objective|zero median ms|search median ms|
|---:|---:|---:|---:|---:|---:|---:|---:|
|100|200|102|300|-493|-243|0.31|1.63|
|1000|2000|1002|3000|-4993|-2493|37.90|140.75|
|10000|20000|10002|30000|-49993|-24993|82.90|243.66|
|20000|40000|20002|60000|-99993|-49993|60.39|411.26|
Scale 20k blocks: 5 evaluations, 2 sweeps, 40000 switches across all repair seeds (not unique final modified blocks), 2380020 counted work. RSS whole process 123244–124144 KiB. Search slower than zero-only path, improves quality rather than speed. Standalone existing verifier rebuilt, accepted valid and bound-only small fixtures; rejected 7 altered certificates/models. Full large replay 1.25s/129216 KiB RSS under 768MiB and one CPU/30s timeout, objective=bound=-49993, producerInvoked=false. Model 5801381 bytes, proof 566875 bytes; hashes/receipts committed, payload local regenerable. No competitor timing or industrial claim.
