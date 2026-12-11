"""ADV-R01-E7: discovery of higher-order (multi-element) relations with known ground truth.

    python -I -B adv_r01_discovery.py BUNDLE_DIR OUT_JSON

Model (anonymous numbers): rows[i][j] = {resource: load} is option j of operation i;
caps[resource]; nogoods = tuples of (operation, frozenset(options)). An ELEMENT is a pair
(i, j). A plan picks one option per operation.

Two relation notions are measured:
  MIPA  minimal infeasible partial assignment: a set S of elements on distinct operations
        that no feasible plan extends, while every S minus one element is extended by some
        feasible plan. This is "{A, M} -> X": A alone fine, M alone fine, together impossible.
        rank = |S|. For |S| >= 3 every pair of S is feasible, so no pairwise method sees it.
  MFR   maximal forbidden rectangle (the R10.31 notion): per-operation option subsets whose
        whole Cartesian product is infeasible and which become feasible when any single
        removed option is restored. rank = number of operations restricted.

Ground truth is computed by exhaustive enumeration written for this file only.
"""
import itertools
import json
import random
import sys
import time
from pathlib import Path

import numpy as np

BUNDLE, OUT = Path(sys.argv[1]), Path(sys.argv[2])
sys.path.insert(0, str(BUNDLE))


# ------------------------------------------------------------------ generator
def planted_model(seed, n, kmin=2, kmax=4, bg=3, slack=0.85, plant=(2, 3, 4), parity=True):
    """Independent generator. Ragged options, dense random background loads, and planted
    relations whose ground truth is known by construction:
      capacity relation of rank r: r chosen elements load a private resource X with 10
      each, every other option loads X with 0, cap(X) = 10 (r - 1).
      parity relation of rank 3: on three operations, options carry a bit (j % 2); the
      combinations with odd bit sum are forbidden by four rank-3 nogood clauses.
    Returns (model, planted list) or None when the model is infeasible."""
    r = random.Random(seed)
    k = [r.randint(kmin, kmax) for _ in range(n)]
    rows = [[{("bg", a): r.randint(0, 9) for a in range(bg)} for _ in range(ki)] for ki in k]
    caps = {("bg", a): int(slack * sum(max(o[("bg", a)] for o in row) for row in rows)) for a in range(bg)}
    nog, planted = [], []
    for t, rank in enumerate(plant):
        ops = r.sample(range(n), rank)
        elems = tuple(sorted((i, r.randrange(k[i])) for i in ops))
        key = ("X", t)
        for i, row in enumerate(rows):
            for j, o in enumerate(row):
                o[key] = 10 if (i, j) in elems else 0
        caps[key] = 10 * (rank - 1)
        planted.append(dict(kind="capacity", rank=rank, elements=elems, resource=repr(key)))
    if parity:
        ops = sorted(r.sample(range(n), 3))
        for bits3 in itertools.product((0, 1), repeat=3):
            if sum(bits3) % 2:
                nog.append(tuple((i, frozenset(j for j in range(k[i]) if j % 2 == b)) for i, b in zip(ops, bits3)))
        planted.append(dict(kind="parity", rank=3, operations=ops))
    return (rows, caps, nog), planted


# ------------------------------------------------------------------ exact truth (small n)
def feasible(c, plan):
    rows, caps, nog = c
    load = {}
    for i, j in enumerate(plan):
        for key, v in rows[i][j].items():
            load[key] = load.get(key, 0) + v
    return all(v <= caps[key] for key, v in load.items()) and not any(all(plan[i] in a for i, a in cl) for cl in nog)


def all_plans(c):
    return [p for p in itertools.product(*(range(len(r)) for r in c[0])) if feasible(c, p)]


def truth_mipa(c, plans):
    """All MIPAs of every rank, by enumerating every partial assignment."""
    n = len(c[0])
    ext = set()
    for p in plans:
        for mask in range(1 << n):
            ext.add(tuple((i, p[i]) for i in range(n) if mask >> i & 1))
    out = []
    for size in range(1, n + 1):
        for ops in itertools.combinations(range(n), size):
            for opts in itertools.product(*(range(len(c[0][i])) for i in ops)):
                s = tuple(zip(ops, opts))
                if s not in ext and all(s[:x] + s[x + 1:] in ext for x in range(size)):
                    out.append(s)
    return out


def truth_mfr(c, plans):
    """All maximal forbidden rectangles, by enumerating every rectangle (small n only)."""
    rows = c[0]
    n = len(rows)
    full = [(1 << len(r)) - 1 for r in rows]
    P = np.array(plans, dtype=np.int64).reshape(-1, n)
    onehot = [(1 << P[:, i]) for i in range(n)] if len(plans) else None

    def forbidden(d):
        if not len(plans):
            return True
        ok = np.ones(len(plans), dtype=bool)
        for i in range(n):
            ok &= (onehot[i] & d[i]) != 0
        return not ok.any()
    out = []
    for d in itertools.product(*(range(1, f + 1) for f in full)):
        if d == tuple(full) or not forbidden(d):
            continue
        if all(not forbidden(d[:i] + (d[i] | 1 << j,) + d[i + 1:])
               for i in range(n) for j in range(len(rows[i])) if not d[i] >> j & 1):
            out.append(d)
    return out


# ------------------------------------------------------------------ exact oracle (any n)
class Oracle:
    """Exact extendability test: DFS over operations with suffix-minimum capacity pruning
    and clause checks at the clause's last operation. Exact unless the node cap is hit."""

    def __init__(self, c):
        self.rows, self.caps, nog = c
        self.n = len(self.rows)
        self.keys = list(self.caps)
        self.kix = {k: t for t, k in enumerate(self.keys)}
        self.L = [[[o.get(k, 0) for k in self.keys] for o in row] for row in self.rows]
        self.byLast = [[] for _ in range(self.n)]
        for cl in nog:
            self.byLast[max(i for i, _ in cl)].append(cl)

    def extend(self, fixed, node_cap=2_000_000):
        dom = [[fixed[i]] if i in fixed else list(range(len(self.rows[i]))) for i in range(self.n)]
        m = len(self.keys)
        suf = [[0] * m for _ in range(self.n + 1)]
        for i in range(self.n - 1, -1, -1):
            for t in range(m):
                suf[i][t] = suf[i + 1][t] + min(self.L[i][j][t] for j in dom[i])
        cap = [self.caps[k] for k in self.keys]
        load = [0] * m
        plan = [0] * self.n
        nodes = [0]

        def rec(i):
            if i == self.n:
                return True
            for j in dom[i]:
                nodes[0] += 1
                if nodes[0] > node_cap:
                    raise TimeoutError
                row = self.L[i][j]
                if any(load[t] + row[t] + suf[i + 1][t] > cap[t] for t in range(m)):
                    continue
                plan[i] = j
                if any(all(plan[a] in s for a, s in cl) for cl in self.byLast[i]):
                    continue
                for t in range(m):
                    load[t] += row[t]
                ok = rec(i + 1)
                for t in range(m):
                    load[t] -= row[t]
                if ok:
                    return True
            return False
        try:
            return (True, list(plan)) if rec(0) else (False, None)
        except TimeoutError:
            return None, None


def explain(c, S):
    """Certificate for an infeasible set S: a single resource whose mandatory load already
    exceeds its capacity (the 'X' in {A, M} -> X), or a nogood clause S matches."""
    rows, caps, nog = c
    fixed = dict(S)
    for key, cap in caps.items():
        lb = sum(rows[i][fixed[i]].get(key, 0) if i in fixed else min(o.get(key, 0) for o in rows[i])
                 for i in range(len(rows)))
        if lb > cap:
            return dict(type="resource", resource=repr(key), mandatory_load=lb, capacity=cap)
    for t, cl in enumerate(nog):
        if all(i in fixed and fixed[i] in a for i, a in cl):
            return dict(type="nogood", clause=t)
    return dict(type="search")   # proved only by exhaustive search (no single-row reason)


# ------------------------------------------------------------------ discovery algorithms
def pairwise(c, oracle):
    """Baseline: every single element and every pair, exact. Sees rank <= 2 only."""
    n = len(c[0])
    found, ok1 = [], set()
    for i in range(n):
        for j in range(len(c[0][i])):
            if oracle.extend({i: j})[0]:
                ok1.add((i, j))
            else:
                found.append(((i, j),))
    for (a, x), (b, y) in itertools.combinations(sorted(ok1), 2):
        if a != b and oracle.extend({a: x, b: y})[0] is False:
            found.append(((a, x), (b, y)))
    return found


def levelwise(c, oracle, kmax, budget_s, reuse=False):
    """New: level-wise exact MIPA enumeration (Apriori over partial assignments).
    Level k candidates are sets of k elements on distinct operations whose every
    (k-1)-subset is extendable; each candidate is tested exactly. A non-extendable candidate
    is minimal by construction. Every reported relation carries an explanation and one
    deletion witness per element (a feasible plan extending S minus that element).
    Complete for all ranks <= kmax when it finishes; reports the last complete rank.
    reuse=True (witness reuse): every feasible plan found is indexed by element; a candidate
    contained in a known feasible plan is extendable without calling the oracle. This does
    not change the result, only the number of exact searches."""
    t0 = time.perf_counter()
    n = len(c[0])
    ext = {(): oracle.extend({})[1]}
    relations, complete_rank, unknown = [], 0, 0
    pool, index, calls = [], {}, [0]

    def remember(plan):
        pid = len(pool)
        pool.append(plan)
        for e in enumerate(plan):
            index.setdefault(e, set()).add(pid)

    def known(z):
        ids = None
        for e in z:
            ids = index.get(e, set()) if ids is None else ids & index.get(e, set())
            if not ids:
                return None
        return pool[next(iter(ids))]
    if reuse and ext[()] is not None:
        remember(ext[()])
    level = [()]
    for k in range(1, kmax + 1):
        cand = set()
        for s in level:
            last = s[-1][0] if s else -1
            for i in range(last + 1, n):
                for j in range(len(c[0][i])):
                    z = s + ((i, j),)
                    if all(z[:x] + z[x + 1:] in ext for x in range(k)):
                        cand.add(z)
        nxt = []
        for z in sorted(cand):
            if time.perf_counter() - t0 > budget_s:
                return relations, complete_rank, unknown + 1, round(time.perf_counter() - t0, 3), calls[0]
            plan = known(z) if reuse else None
            if plan is not None:
                ok = True
            else:
                calls[0] += 1
                ok, plan = oracle.extend(dict(z))
                if ok and reuse:
                    remember(plan)
            if ok:
                ext[z] = plan
                nxt.append(z)
            elif ok is False:
                wit = [ext[z[:x] + z[x + 1:]] for x in range(k)]
                relations.append(dict(elements=z, rank=k, why=explain(c, z), deletion_witnesses=wit))
            else:
                unknown += 1
        level = nxt
        if not unknown:
            complete_rank = k
        if not level:
            complete_rank = kmax if not unknown else complete_rank
            break
    return relations, complete_rank, unknown, round(time.perf_counter() - t0, 3), calls[0]


def check_relation(c, rel):
    """Independent re-check of one reported MIPA: every deletion witness is feasible and
    extends S minus one element, and the explanation (when not 'search') holds."""
    S = rel["elements"]
    for x, plan in enumerate(rel["deletion_witnesses"]):
        rest = S[:x] + S[x + 1:]
        if not (feasible(c, plan) and all(plan[i] == j for i, j in rest)):
            return False
    return rel["why"]["type"] in ("resource", "nogood", "search")


# ------------------------------------------------------------------ experiment
def rank_table(true_sets, found_sets):
    out = {}
    for k in sorted({len(s) for s in true_sets} | {len(s) for s in found_sets}):
        T = {s for s in true_sets if len(s) == k}
        F = {s for s in found_sets if len(s) == k}
        out[k] = dict(true=len(T), found=len(F), correct=len(T & F), false=len(F - T))
    return out


def main():
    import r131_cegar as CEG

    report = dict(small=[], medium=[])
    # --- small: exhaustive truth for both notions
    agg = dict(pairwise={}, levelwise={}, cegar_mfr=dict(true=0, found=0, correct=0, false=0, complete=0, runs=0),
               cegar_mipa_implied=dict(true=0, implied=0), planted=dict(total=0, found_levelwise=0, found_pairwise=0),
               checks=dict(relations=0, failed=0), why={})
    for seed in range(40):
        n = 5 + seed % 2
        c, planted = planted_model(1000 + seed, n, kmax=3)
        plans = all_plans(c)
        if not plans:
            continue
        T = set(truth_mipa(c, plans))
        O = Oracle(c)
        pw = set(pairwise(c, O))
        rels, crank, unk, sec, _ = levelwise(c, O, n, 60)
        lw = {r["elements"] for r in rels}
        for r in rels:
            agg["checks"]["relations"] += 1
            agg["checks"]["failed"] += not check_relation(c, r)
            agg["why"][r["why"]["type"]] = agg["why"].get(r["why"]["type"], 0) + 1
        for name, F in (("pairwise", pw), ("levelwise", lw)):
            for k, row in rank_table(T, F).items():
                a = agg[name].setdefault(k, dict(true=0, found=0, correct=0, false=0))
                for f in a:
                    a[f] += row[f]
        for p in planted:
            if p["kind"] == "capacity":
                agg["planted"]["total"] += 1
                agg["planted"]["found_levelwise"] += p["elements"] in lw
                agg["planted"]["found_pairwise"] += p["elements"] in pw
        # R10.31 CEGAR (previous agent) on the same model, notion MFR
        M = set(truth_mfr(c, plans))
        rules, stat, _ = CEG.discover(c, 400, 10)
        a = agg["cegar_mfr"]
        a["runs"] += 1
        a["complete"] += stat["status"] == "complete_master"
        a["true"] += len(M)
        a["found"] += len(rules)
        a["correct"] += len(set(rules) & M)
        a["false"] += len(set(rules) - M)
        # which MIPAs are implied by a discovered rectangle restricted exactly on S's operations
        imp = 0
        for s in T:
            ops = {i for i, _ in s}
            full = [(1 << len(r)) - 1 for r in c[0]]
            if any({i for i in range(n) if d[i] != full[i]} == ops and all(d[i] >> j & 1 for i, j in s) for d in rules):
                imp += 1
        agg["cegar_mipa_implied"]["true"] += len(T)
        agg["cegar_mipa_implied"]["implied"] += imp
        report["small"].append(dict(seed=1000 + seed, n=n, feasible_plans=len(plans), mipa_true=len(T),
                                    mfr_true=len(M), cegar_status=stat["status"], levelwise_complete_rank=crank))
    report["small_summary"] = agg
    print(json.dumps(agg, indent=1), flush=True)
    OUT.write_text(json.dumps(report, indent=1, default=str))

    # --- medium: no exhaustive truth; levelwise is complete up to its reported rank,
    #     planted relations are known; compare with CEGAR under equal wall-clock budget.
    for n, seed in [(12, 2012), (16, 2016), (20, 2020), (30, 2030), (40, 2040)]:
        c, planted = planted_model(seed, n, kmax=4, bg=4, slack=.8)
        O = Oracle(c)
        if not O.extend({})[0]:
            continue
        rels2, crank2, unk2, sec2, calls2 = levelwise(c, O, 4, 60, reuse=True)
        rels, crank, unk, sec, calls1 = levelwise(c, O, 4, 60)
        lw = {r["elements"] for r in rels}
        lw2 = {r["elements"] for r in rels2}
        bad = sum(not check_relation(c, r) for r in rels)
        t = time.perf_counter()
        rules, stat, _ = CEG.discover(c, 100000, sec)
        full = [(1 << len(r)) - 1 for r in c[0]]
        planted_cap = [p for p in planted if p["kind"] == "capacity"]
        par = [p for p in planted if p["kind"] == "parity"][0]["operations"]
        row = dict(n=n, seed=seed, options=sum(map(len, c[0])),
                   levelwise=dict(seconds=sec, complete_rank=crank, unknown=unk, relations=len(rels),
                                  by_rank={k: sum(r["rank"] == k for r in rels) for k in range(1, 5)},
                                  why={w: sum(r["why"]["type"] == w for r in rels) for w in ("resource", "nogood", "search")},
                                  failed_checks=bad,
                                  planted_found=sum(p["elements"] in lw for p in planted_cap),
                                  parity_relations=sum({i for i, _ in s} == set(par) for s in lw)),
                   levelwise_reuse=dict(seconds=sec2, complete_rank=crank2, unknown=unk2, relations=len(rels2),
                                        oracle_calls=calls2, oracle_calls_without_reuse=calls1,
                                        by_rank={k: sum(r["rank"] == k for r in rels2) for k in range(1, 5)},
                                        failed_checks=sum(not check_relation(c, r) for r in rels2),
                                        agrees_with_plain_up_to_common_rank=({s for s in lw2 if len(s) <= min(crank, crank2)}
                                                                             == {s for s in lw if len(s) <= min(crank, crank2)}),
                                        planted_found=sum(p["elements"] in lw2 for p in planted_cap)),
                   cegar=dict(seconds=round(time.perf_counter() - t, 3), status=stat["status"], rectangles=len(rules),
                              by_rank={k: sum(sum(d[i] != full[i] for i in range(n)) == k for d in rules) for k in range(1, n + 1)
                                       if any(sum(d[i] != full[i] for i in range(n)) == k for d in rules)},
                              planted_implied=sum(any({i for i in range(n) if d[i] != full[i]} == {i for i, _ in p["elements"]}
                                                      and all(d[i] >> j & 1 for i, j in p["elements"]) for d in rules)
                                                  for p in planted_cap)),
                   planted_capacity=len(planted_cap))
        report["medium"].append(row)
        print(json.dumps(row), flush=True)
        OUT.write_text(json.dumps(report, indent=1, default=str))
    OUT.write_text(json.dumps(report, indent=1, default=str))


if __name__ == "__main__":
    main()
