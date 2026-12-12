"""ADV-R03-E1: model generator WITHOUT a planted plan.

R37 `r126_ragged.make(n, m, seed, "dense", small=True)` draws a plan first, sets every
capacity to that plan's exact load, and repairs every nogood clause the plan would match. The
plan is therefore guaranteed feasible and sits on the capacity boundary of every resource;
the discovered relations are shaped around it.

This generator is the same model family with the plan removed:
  - same option counts (1..4 per operation), same dense loads (1..25 on every resource),
  - same nogood layout (one clause per block of 5 consecutive operations, each operation
    restricted to a random half of its options), but NO repair: a clause may forbid anything,
  - capacity of resource r: Smin_r + round(t * (Smax_r - Smin_r)), where Smin_r / Smax_r are
    the sums over operations of the smallest / largest load on r. t in [0, 1] is tightness
    (0: only plans at the per-resource minimum; 1: no capacity constraint binds).
No plan is drawn, so feasibility is unknown at generation time and must be decided by search;
the instance may be infeasible.

Pure Python, no dependency on the research bundle. Same model tuple as the bundle:
(rows, caps, nogoods) with rows[i][j] = {("r", a): load}, nogoods = tuples of (op, frozenset).
"""
import random


def unplanted_model(seed, n, m, t, kmin=1, kmax=4, block=5):
    rng = random.Random(seed)
    sizes = [rng.randint(kmin, kmax) for _ in range(n)]
    rows = [[{("r", a): rng.randint(1, 25) for a in range(m)} for _ in range(k)] for k in sizes]
    caps = {}
    for a in range(m):
        key = ("r", a)
        lo = sum(min(o[key] for o in row) for row in rows)
        hi = sum(max(o[key] for o in row) for row in rows)
        caps[key] = lo + round(t * (hi - lo))
    nog = []
    for i in range(0, n - block + 1, block):
        cl = []
        for j in range(i, i + block):
            a = {0} if sizes[j] == 1 else set(rng.sample(range(sizes[j]), max(1, sizes[j] // 2)))
            cl.append((j, frozenset(a)))
        nog.append(tuple(cl))
    return rows, caps, nog
