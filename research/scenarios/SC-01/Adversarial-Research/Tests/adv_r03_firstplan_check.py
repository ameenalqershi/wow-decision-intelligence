"""ADV-R03-E2: stronger first-plan (root) search in Discover, oracle variants v0..v3.

    python -I -B -u adv_r03_firstplan_check.py BUNDLE_DIR OLD_DISCOVER NEW_DISCOVER HCOUNT_EXE E1_JSON OUT_JSON [phase]

Baseline : v0 (the ADV-R02 oracle) on the same models, same node cap 2e6.
Data     : unplanted models (adv_r03_unplanted.py) where E1 left the root unknown:
           n40 and n60, m=15, t in {0.25 .. 0.50}, 10 seeds each (n60 seeds equal E1's
           threshold seeds); plus R37 dense n60 seed173711 (r126_ragged.make(60, 20, ...)).
Phases (stated before any run):
  regression : (a) new binary, oracle v0, gives exactly the old binary's relations on E1
               medium models n12..n24; (b) v1, v2, v3 equal exhaustive truth (rank <= 4) and
               the root verdict on 120 small unplanted models (E1 small set) and 40 planted
               models (D.planted_model).
  root       : each variant decides the root of every hard model (kmax=1, 1 s level budget,
               node cap 2e6, local search 200,000 steps). A returned root plan is evaluated
               directly (D.feasible); model_infeasible is re-checked by HCount (cap 2e7) and,
               independently, by arithmetic on the exported surrogate weights (one weighted sum
               of domain minima above the weighted capacity proves that no plan exists).
  discover   : the best variant (most roots decided in 'root') reruns 6 E1 medium rows (the four
               n40 rows with unknown root, n60 t0.5 and t0.6, same seeds; shortened from all
               n>=40 rows at the user's request) and the dense R37 n60 models seed7114 and
               seed173711; kmax=4, 120 s; checks as E1.
Acceptance:
  B1 regression : 0 differences in (a); 0 missed / false / root disagreements in (b).
  B2 root       : 0 wrong verdicts: no returned plan infeasible, no HCount count > 0 for a
                  model_infeasible, no two variants disagreeing on a decided root.
  B3            : measurement. An improvement is claimed only for more decided roots than v0
                  on the same models.
"""
import importlib.util
import json
import random
import subprocess
import sys
import tempfile
import time
from pathlib import Path

BUNDLE, OLD, NEW, HC, E1, OUT = (Path(sys.argv[1]), sys.argv[2], sys.argv[3], sys.argv[4],
                                 Path(sys.argv[5]), Path(sys.argv[6]))
PHASE = sys.argv[7] if len(sys.argv) > 7 else "all"
HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(BUNDLE))
sys.argv = [sys.argv[0], str(BUNDLE), "unused.json"]


def load(name, rel):
    spec = importlib.util.spec_from_file_location(name, HERE.parent / "Experimental-Algorithms" / rel)
    mod = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(mod)
    return mod


D = load("disc", "adv_r01_discovery.py")
G = load("unplanted", "adv_r03_unplanted.py")
VARIANTS = ("v0", "v1", "v2", "v3")


def to_json(c, domain=None):
    rows, cap, nog = c
    keys = sorted(cap, key=repr)
    ix = {k: i for i, k in enumerate(keys)}
    return dict(name="m", fingerprint="-", caps=[cap[k] for k in keys],
                rows=[[{str(ix[k]): v for k, v in o.items()} for o in r] for r in rows],
                nogoods=[[[i, sorted(a)] for i, a in cl] for cl in nog],
                domain=domain or [list(range(len(r))) for r in rows])


def run(exe, c, kmax, budget, nodecap, tmp, oracle=None, ls=200_000):
    f = Path(tmp) / "m.json"
    f.write_text(json.dumps(to_json(c)))
    cmd = [exe, str(f), str(kmax), str(budget), str(nodecap), "1"] + ([oracle, str(ls)] if oracle else [])
    t = time.perf_counter()
    p = subprocess.run(cmd, capture_output=True, text=True)
    if p.returncode:
        raise RuntimeError(p.stderr[-2000:])
    r = json.loads(p.stdout)
    r["wall"] = round(time.perf_counter() - t, 3)
    return r


def hcount(c, fixed, tmp, cap):
    dom = [list(range(len(r))) for r in c[0]]
    for i, j in fixed:
        dom[i] = [j]
    f = Path(tmp) / "h.json"
    f.write_text(json.dumps(to_json(c, dom)))
    r = json.loads(subprocess.run([HC, str(f), str(cap)], capture_output=True, text=True, check=True).stdout)
    return None if not r["exact"] else int(r["feasible"])


def surrogate_certificate(c, weights):
    """Independent arithmetic check of a root infeasibility certificate: for integer weights
    mu >= 0 over the resources (Discover index = sorted key order), every plan has
    sum_i mu.load(i, j_i) >= sum_i min_j mu.load(i, j) > mu.cap, so no plan is feasible."""
    rows, cap, _ = c
    keys = sorted(cap, key=repr)
    for mu in weights:
        lb = sum(min(sum(m * o.get(k, 0) for m, k in zip(mu, keys)) for o in row) for row in rows)
        if lb > sum(m * cap[k] for m, k in zip(mu, keys)):
            return True
    return False


def rel_set(r):
    return {tuple(tuple(e) for e in x["elements"]) for x in r.get("relations", [])}


def witnesses_ok(c, x):
    S = [tuple(e) for e in x["elements"]]
    for t, plan in enumerate(x["deletion_witnesses"]):
        rest = S[:t] + S[t + 1:]
        if not (D.feasible(c, tuple(plan)) and all(plan[i] == j for i, j in rest)):
            return False
    return True


def r126_make():
    """The bundle's own r126_ragged.make and r108_diverse.verify, compiled from their source
    text without executing the modules' imports (they import ortools, which make() does not
    use). The code is the bundle's, unmodified."""
    import ast
    import collections
    ns = {"random": random, "collections": collections}
    for fname, fn in (("r108_diverse.py", "verify"), ("r126_ragged.py", "make")):
        tree = ast.parse((BUNDLE / fname).read_text(encoding="utf-8"))
        node = next(x for x in tree.body if isinstance(x, ast.FunctionDef) and x.name == fn)
        exec(compile(ast.Module(body=[node], type_ignores=[]), fname, "exec"), ns)
    return ns["make"]


def hard_models():
    out = []
    for n in (40, 60):
        for t in (0.25, 0.3, 0.35, 0.4, 0.45, 0.5):
            for s in range(10):
                seed = 90000 + 1000 * n + s
                out.append((f"unplanted n{n} t{t} s{seed}", G.unplanted_model(seed, n, 15, t)))
    out.append(("r37_dense n60 seed173711", r126_make()(60, 20, 173711, "dense", True)[0]))
    return out


report = json.loads(OUT.read_text()) if OUT.exists() else {}
e1 = json.loads(E1.read_text())


def save():
    OUT.write_text(json.dumps(report, indent=1))


with tempfile.TemporaryDirectory() as tmp:
    if PHASE in ("all", "regression"):
        diffs, checked = [], 0
        for row in e1["medium"]:
            if row.get("status") != "ok" or row["n"] > 24:
                continue
            c = G.unplanted_model(row["seed"], row["n"], row["m"], row["t"])
            a, b = run(OLD, c, 4, 120, 2_000_000, tmp), run(NEW, c, 4, 120, 2_000_000, tmp, "v0")
            checked += 1
            if rel_set(a) != rel_set(b) or a["complete_rank"] != b["complete_rank"]:
                diffs.append(row["seed"])
        agg = {}
        models = []
        for dt in (-0.05, 0.0, 0.05, 0.15):
            t = round(e1["threshold"]["8"]["t50"] + dt, 2)
            for s in range(30):
                models.append(G.unplanted_model(70000 + s + int(t * 1000) * 100, 5 + s % 4, 6, t))
        for s in range(40):
            models.append(D.planted_model(1000 + s, 5 + s % 2, kmax=3)[0])
        for c in models:
            plans = D.all_plans(c)
            T = {x for x in D.truth_mipa(c, plans) if len(x) <= 4} if plans else set()
            for v in VARIANTS[1:]:
                r = run(NEW, c, 4, 60, 10**8, tmp, v, 20_000)
                a = agg.setdefault(v, dict(models=0, root_agree=0, missed=0, false=0, bad_witness=0, bad_root_plan=0))
                a["models"] += 1
                a["root_agree"] += (r["status"] == "model_infeasible") == (not plans)
                if r["status"] == "ok":
                    a["bad_root_plan"] += not D.feasible(c, tuple(r["root_plan"]))
                    F = rel_set(r)
                    a["missed"] += len(T - F)
                    a["false"] += len(F - T)
                    a["bad_witness"] += sum(not witnesses_ok(c, x) for x in r["relations"])
        report["regression"] = dict(v0_old_vs_new_models=checked, v0_differences=diffs, exhaustive=agg)
        print("REGRESSION", json.dumps(report["regression"]), flush=True)
        save()

    if PHASE in ("all", "root"):
        rows = []
        for name, c in hard_models():
            row = dict(model=name)
            hc_cache = []
            for v in VARIANTS:
                r = run(NEW, c, 1, 1, 2_000_000, tmp, v)
                st = r["status"]
                x = dict(status=st, root_seconds=r.get("root_seconds"), root_nodes=r.get("root_nodes"),
                         root_by=r.get("root_by"), ls_steps=r.get("ls_steps"), wall=r["wall"])
                if st == "ok":
                    x["plan_ok"] = D.feasible(c, tuple(r["root_plan"]))
                elif st == "model_infeasible":
                    x["surrogate_certificate"] = surrogate_certificate(c, r.get("surrogate_weights") or [])
                    if not hc_cache:
                        hc_cache.append(hcount(c, [], tmp, 20_000_000))
                    z = hc_cache[0]
                    x["hcount"] = "unfinished" if z is None else z
                row[v] = x
            decided = {row[v]["status"] for v in VARIANTS} - {"unknown_root"}
            row["conflict"] = len(decided) > 1
            rows.append(row)
            print("ROOT", name, " ".join(f"{v}={row[v]['status'][:8]}/{row[v]['root_seconds']}" for v in VARIANTS),
                  "CONFLICT" if row["conflict"] else "", flush=True)
            report["root"] = rows
            save()
        summ = {}
        for v in VARIANTS:
            summ[v] = dict(feasible=sum(r[v]["status"] == "ok" for r in rows),
                           infeasible=sum(r[v]["status"] == "model_infeasible" for r in rows),
                           unknown=sum(r[v]["status"] == "unknown_root" for r in rows),
                           bad_plan=sum(r[v].get("plan_ok") is False for r in rows),
                           hcount_refuted=sum(isinstance(r[v].get("hcount"), int) and r[v]["hcount"] > 0 for r in rows),
                           infeasible_by_certificate=sum(r[v].get("surrogate_certificate") is True for r in rows),
                           infeasible_by_hcount=sum(r[v].get("hcount") == 0 for r in rows),
                           infeasible_unconfirmed=sum(r[v]["status"] == "model_infeasible" and r[v].get("hcount") != 0
                                                      and r[v].get("surrogate_certificate") is not True for r in rows),
                           seconds=round(sum(r[v]["wall"] for r in rows), 1))
        summ["conflicts"] = sum(r["conflict"] for r in rows)
        report["root_summary"] = summ
        print("ROOT-SUMMARY", json.dumps(summ), flush=True)
        save()

    if PHASE in ("all", "discover"):
        summ = report["root_summary"]
        best = max(VARIANTS, key=lambda v: (summ[v]["feasible"] + summ[v]["infeasible"], -VARIANTS.index(v)))
        rows = []
        # Shortened on 2026-12-12 at the user's request (time): the four n40 rows whose root E1
        # left unknown, the first E1 row at n60 t0.5 and t0.6, and the two R37 dense n60 models.
        keep = {70000, 70009, 70010, 70100, 90000, 90100}
        cases = [(f"e1 n{r['n']} t{r['t']} s{r['seed']}", G.unplanted_model(r["seed"], r["n"], r["m"], r["t"]), r)
                 for r in e1["medium"] if not r.get("summary") and r["seed"] in keep]
        make = r126_make()
        for seed, m in ((7114, 15), (173711, 20)):
            cases.append((f"r37_dense n60 seed{seed}", make(60, m, seed, "dense", True)[0], None))
        for name, c, old in cases:
            r = run(NEW, c, 4, 120, 2_000_000, tmp, best)
            row = dict(model=name, oracle=best, status=r["status"], e1_status=old and old.get("status"),
                       e1_complete_rank=old and old.get("complete_rank"))
            if r["status"] == "ok":
                rels = r["relations"]
                need = [[tuple(e) for e in x["elements"]] for x in rels
                        if D.explain(c, [tuple(e) for e in x["elements"]])["type"] not in ("resource", "nogood")]
                sample = need if len(need) <= 400 else random.Random(0).sample(need, 400)
                zs = [hcount(c, S, tmp, 5_000_000) for S in sample]
                row.update(complete_rank=r["complete_rank"], timed_out=r["timed_out"], unknown=r["unknown"],
                           seconds=r["seconds"], root_seconds=r["root_seconds"], root_by=r["root_by"],
                           relations=len(rels), by_rank={k: sum(x["rank"] == k for x in rels) for k in range(1, 5)},
                           bad_witnesses=sum(not witnesses_ok(c, x) for x in rels),
                           plan_ok=D.feasible(c, tuple(r["root_plan"])), search_relations=len(need),
                           hcount_zero=sum(z == 0 for z in zs), hcount_unfinished=sum(z is None for z in zs),
                           hcount_refuted=sum(z is not None and z > 0 for z in zs),
                           relation_list=[[x["elements"], x["why"]] for x in rels])
            rows.append(row)
            print("DISCOVER", json.dumps({k: v for k, v in row.items() if k != "relation_list"}), flush=True)
            report["discover"] = rows
            save()
