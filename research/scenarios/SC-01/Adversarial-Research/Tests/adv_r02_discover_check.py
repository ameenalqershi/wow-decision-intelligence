"""ADV-R02: verify and measure the C# Discover engine.

    python -I -B -u adv_r02_discover_check.py BUNDLE_DIR DISCOVER_EXE HCOUNT_EXE OUT_JSON [phase]

phase "small"  : exhaustive truth (all MIPAs of rank <= 4) on 120 small models from three
                 generators; Discover must return exactly the truth, with and without
                 search-rule learning.
phase "medium" : planted models n12..n60 and R37 dense models; every reported relation is
                 re-checked independently: deletion witnesses by direct evaluation, and
                 infeasibility by HCount (a different exact counter, static order, no
                 propagation) with the relation's operations fixed (count must be 0).
                 The R10.31 CEGAR runs with the same wall-clock budget.
"""
import importlib.util
import json
import random
import subprocess
import sys
import tempfile
import time
from pathlib import Path

BUNDLE, DISC, HC, OUT = Path(sys.argv[1]), sys.argv[2], sys.argv[3], Path(sys.argv[4])
PHASE = sys.argv[5] if len(sys.argv) > 5 else "all"
sys.path.insert(0, str(BUNDLE))
HERE = Path(__file__).resolve().parent
sys.argv = [sys.argv[0], str(BUNDLE), "unused.json"]
spec = importlib.util.spec_from_file_location("disc", HERE.parent / "Experimental-Algorithms" / "adv_r01_discovery.py")
D = importlib.util.module_from_spec(spec)
spec.loader.exec_module(D)
import r108_diverse as R108  # noqa: E402
import r126_ragged as R126  # noqa: E402


def to_json(c, domain=None):
    rows, cap, nog = c
    keys = sorted(cap, key=repr)
    ix = {k: i for i, k in enumerate(keys)}
    return dict(name="m", fingerprint="-", caps=[cap[k] for k in keys],
                rows=[[{str(ix[k]): v for k, v in o.items()} for o in r] for r in rows],
                nogoods=[[[i, sorted(a)] for i, a in cl] for cl in nog],
                domain=domain or [list(range(len(r))) for r in rows])


def discover(c, kmax, budget, nodecap, learn, tmp):
    f = Path(tmp) / "m.json"
    f.write_text(json.dumps(to_json(c)))
    t = time.perf_counter()
    p = subprocess.run([DISC, str(f), str(kmax), str(budget), str(nodecap), "1" if learn else "0"],
                       capture_output=True, text=True)
    if p.returncode:
        raise RuntimeError(p.stderr[-2000:])
    r = json.loads(p.stdout)
    r["wall"] = round(time.perf_counter() - t, 3)
    return r


def rel_set(r):
    return {tuple(tuple(e) for e in x["elements"]) for x in r.get("relations", [])}


def witnesses_ok(c, x):
    S = [tuple(e) for e in x["elements"]]
    for t, plan in enumerate(x["deletion_witnesses"]):
        rest = S[:t] + S[t + 1:]
        if not (D.feasible(c, tuple(plan)) and all(plan[i] == j for i, j in rest)):
            return False
    return True


def hcount_zero(c, S, tmp, cap=20_000_000):
    dom = [list(range(len(r))) for r in c[0]]
    for i, j in S:
        dom[i] = [j]
    f = Path(tmp) / "h.json"
    f.write_text(json.dumps(to_json(c, dom)))
    r = json.loads(subprocess.run([HC, str(f), str(cap)], capture_output=True, text=True, check=True).stdout)
    return None if not r["exact"] else r["feasible"] == "0"


def small_models():
    out = []
    for s in range(40):
        c, _ = D.planted_model(1000 + s, 5 + s % 2, kmax=3)
        out.append(("planted", c))
    for s in range(40):
        c, _ = D.planted_model(5000 + s, 6 + s % 2, kmax=4)
        out.append(("planted_wide", c))
    for s in range(20):
        out.append(("r126_dense", R126.make(5 + s % 3, 4, 61000 + s, "dense", True)[0]))
    for s in range(20):
        out.append(("r108_" + R108.PROFILES[s % 12], R108.gen(4 + s % 2, 52000 + s, R108.PROFILES[s % 12], True, s)))
    return out


report = {}
with tempfile.TemporaryDirectory() as tmp:
    if PHASE in ("all", "small"):
        agg = {}
        for name, c in small_models():
            plans = D.all_plans(c)
            if not plans:
                continue
            T = {s for s in D.truth_mipa(c, plans) if len(s) <= 4}
            for learn in (False, True):
                r = discover(c, 4, 60, 10**8, learn, tmp)
                F = rel_set(r)
                key = f"{name.split('_')[0]}|learn={int(learn)}"
                a = agg.setdefault(key, dict(models=0, true=0, found=0, missed=0, false=0, complete=0, bad_witness=0, rule_hits=0))
                a["models"] += 1
                a["true"] += len(T)
                a["found"] += len(F)
                a["missed"] += len(T - F)
                a["false"] += len(F - T)
                a["complete"] += r["complete_rank"] == 4
                a["bad_witness"] += sum(not witnesses_ok(c, x) for x in r["relations"])
                a["rule_hits"] += r["learned_hits"]
        report["small"] = agg
        print("SMALL", json.dumps(agg, indent=1), flush=True)
        OUT.write_text(json.dumps(report, indent=1))

    if PHASE in ("all", "medium", "dense"):
        import r131_cegar as CEG
        cases = [] if PHASE == "dense" else [("planted", n, D.planted_model(seed, n, kmax=4, bg=4, slack=.8)[0])
                 for n, seed in [(12, 2012), (16, 2016), (20, 2020), (30, 2030), (40, 2040), (60, 2060)]]
        for n, m, seed in [(24, 6, 8113), (32, 6, 8114), (60, 15, 7114), (60, 20, 173711)]:
            cases.append((f"r37_dense_seed{seed}", n, R126.make(n, m, seed, "dense", True)[0]))
        rows = []
        for name, n, c in cases:
            row = dict(model=name, n=n, options=sum(map(len, c[0])))
            for kmax in (3, 4):
                r = discover(c, kmax, 120, 2_000_000, True, tmp)
                if r.get("status") != "ok":
                    row[f"k{kmax}"] = r
                    continue
                rels = r["relations"]
                checked = proved = unproved = 0
                bad = sum(not witnesses_ok(c, x) for x in rels)
                need_search = []
                for x in rels:
                    S = [tuple(e) for e in x["elements"]]
                    # direct arithmetic first (independent of the engine): one resource bound
                    # or one nogood clause already proves infeasibility; else exact HCount.
                    if D.explain(c, S)["type"] in ("resource", "nogood"):
                        checked += 1
                        proved += 1
                        continue
                    need_search.append(S)
                # HCount on every search-proved relation, or a fixed random sample of 400
                sample = need_search if len(need_search) <= 400 else random.Random(0).sample(need_search, 400)
                for S in sample:
                    z = hcount_zero(c, S, tmp, 5_000_000)
                    checked += 1
                    if z is None:
                        unproved += 1
                    else:
                        proved += z
                row[f"k{kmax}"] = dict(complete_rank=r["complete_rank"], timed_out=r["timed_out"], unknown=r["unknown"],
                                       seconds=r["seconds"], relations=len(rels),
                                       by_rank={k: sum(x["rank"] == k for x in rels) for k in range(1, kmax + 1)},
                                       why={w: sum(x["why"] == w for x in rels) for w in ("resource", "nogood", "search")},
                                       oracle_calls=r["oracle_calls"], learn_calls=r["learn_calls"],
                                       learned_hits=r["learned_hits"], witnesses=r["witnesses"],
                                       bad_witnesses=bad, independently_checked=checked,
                                       infeasibility_confirmed=proved, hcount_unfinished=unproved,
                                       search_relations=len(need_search), hcount_sampled=len(sample),
                                       levels=r["levels"],
                                       relation_list=[[x["elements"], x["why"]] for x in rels])
            budget = row["k4"]["seconds"] if isinstance(row.get("k4"), dict) and "seconds" in row["k4"] else 120
            t = time.perf_counter()
            rules, stat, _ = CEG.discover(c, 10**6, max(1.0, budget))
            full = [(1 << len(x)) - 1 for x in c[0]]
            row["cegar"] = dict(seconds=round(time.perf_counter() - t, 2), status=stat["status"], rectangles=len(rules),
                                max_rank=max([0] + [sum(d[i] != full[i] for i in range(n)) for d in rules]))
            rows.append(row)
            print("MEDIUM", json.dumps({k: (v if k not in ("k3", "k4") else {a: b for a, b in v.items() if a not in ("levels", "relation_list")}) for k, v in row.items()}), flush=True)
            report["medium"] = rows
            OUT.write_text(json.dumps(report, indent=1))
