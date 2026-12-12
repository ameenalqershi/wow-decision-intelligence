"""ADV-R03-E1: Discover on models generated WITHOUT a planted plan.

    python -I -B -u adv_r03_unplanted_check.py BUNDLE_DIR DISCOVER_EXE HCOUNT_EXE OUT_JSON [phase]

Baseline : ADV-R02 rows on planted models (R37 dense n24/n32/n60, planted-relation n12..n60),
           Results/ADV-R02/discover-medium.json.
Data     : Experimental-Algorithms/adv_r03_unplanted.py (R37 dense family, plan removed).
Phases (stated before any run):
  threshold : n in {8,12,24,32,60}, t on a 0.05 grid, 10 seeds each; Discover kmax=1 decides
              the root. Every model_infeasible is re-checked by HCount (full domain, count 0).
              Output: feasible fraction per (n, t) and t50(n), the smallest t with >= 50 %.
  small     : n 5..8, t in {t50-.05, t50, t50+.05, t50+.15} of n8, 30 seeds per t. Exhaustive
              truth (all MIPAs of rank <= 4); Discover must equal it with and without learning,
              and must answer model_infeasible exactly when no plan exists.
  medium    : n in {12,16,20,24,32} with m=6 and n in {40,60} with m=15; t in {t50, t50+.1,
              t50+.2} of that n (t50 of the nearest measured n); the first 2 feasible seeds per
              (n, t), skipped infeasible seeds counted; a cell stops after 3 seeds whose root
              stays unknown (first plan not found). Discover kmax=4, 120 s, node cap 2e6,
              learning on. Checks as in ADV-R02: every deletion witness evaluated directly;
              infeasibility by single-row arithmetic or HCount (all, or a fixed sample of 400).
Acceptance:
  A1 small : 0 missed, 0 false, 0 bad witnesses, root verdict equal to exhaustive truth.
  A2 medium: 0 bad witnesses, 0 relations refuted by HCount, every model_infeasible confirmed
             or listed as unconfirmed.
  A3       : measurement only (completeness rank and time against the planted baseline).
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
HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(BUNDLE))
sys.argv = [sys.argv[0], str(BUNDLE), "unused.json"]


def load(name, rel):
    spec = importlib.util.spec_from_file_location(name, HERE.parent / "Experimental-Algorithms" / rel)
    mod = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(mod)
    return mod


D = load("disc", "adv_r01_discovery.py")          # exhaustive truth, explain, feasible
G = load("unplanted", "adv_r03_unplanted.py")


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


def hcount(c, fixed, tmp, cap):
    dom = [list(range(len(r))) for r in c[0]]
    for i, j in fixed:
        dom[i] = [j]
    f = Path(tmp) / "h.json"
    f.write_text(json.dumps(to_json(c, dom)))
    r = json.loads(subprocess.run([HC, str(f), str(cap)], capture_output=True, text=True, check=True).stdout)
    return None if not r["exact"] else int(r["feasible"])


def rel_set(r):
    return {tuple(tuple(e) for e in x["elements"]) for x in r.get("relations", [])}


def witnesses_ok(c, x):
    S = [tuple(e) for e in x["elements"]]
    for t, plan in enumerate(x["deletion_witnesses"]):
        rest = S[:t] + S[t + 1:]
        if not (D.feasible(c, tuple(plan)) and all(plan[i] == j for i, j in rest)):
            return False
    return True


M_OF = {8: 6, 12: 6, 16: 6, 20: 6, 24: 6, 32: 6, 40: 15, 60: 15}
GRID = [round(0.05 * k, 2) for k in range(2, 13)]           # 0.10 .. 0.60
report = json.loads(OUT.read_text()) if OUT.exists() else {}


def save():
    OUT.write_text(json.dumps(report, indent=1))


with tempfile.TemporaryDirectory() as tmp:
    if PHASE in ("all", "threshold"):
        th = {}
        for n in (8, 12, 24, 32, 60):
            rows = []
            for t in GRID:
                cnt = dict(t=t, feasible=0, infeasible=0, infeasible_confirmed=0, infeasible_unconfirmed=0,
                           unknown_root=0, hcount_disagree=0, seconds=0.0)
                for s in range(10):
                    c = G.unplanted_model(90000 + 1000 * n + s, n, M_OF[n], t)
                    r = discover(c, 1, 60, 2_000_000, True, tmp)
                    cnt["seconds"] += r["wall"]
                    st = r.get("status")
                    if st == "ok":
                        cnt["feasible"] += 1
                    elif st == "model_infeasible":
                        cnt["infeasible"] += 1
                        z = hcount(c, [], tmp, 20_000_000)
                        if z is None:
                            cnt["infeasible_unconfirmed"] += 1
                        elif z == 0:
                            cnt["infeasible_confirmed"] += 1
                        else:
                            cnt["hcount_disagree"] += 1
                    else:
                        cnt["unknown_root"] += 1
                cnt["seconds"] = round(cnt["seconds"], 2)
                rows.append(cnt)
                print("THRESH", n, json.dumps(cnt), flush=True)
            t50 = next((x["t"] for x in rows if x["feasible"] >= 5), None)
            th[str(n)] = dict(m=M_OF[n], t50=t50, grid=rows)
            report["threshold"] = th
            save()

    def t50_of(n):
        th = report["threshold"]
        near = min((int(k) for k in th if th[k]["t50"] is not None), key=lambda k: abs(k - n))
        return th[str(near)]["t50"]

    if PHASE in ("all", "small"):
        agg = {}
        t8 = t50_of(8)
        for dt in (-0.05, 0.0, 0.05, 0.15):
            t = round(t8 + dt, 2)
            for s in range(30):
                n = 5 + s % 4
                c = G.unplanted_model(70000 + s + int(t * 1000) * 100, n, 6, t)
                plans = D.all_plans(c)
                for learn in (False, True):
                    a = agg.setdefault(f"t={t}|learn={int(learn)}", dict(models=0, infeasible=0, root_agree=0, true=0, found=0,
                                                                     missed=0, false=0, complete=0, bad_witness=0))
                    a["models"] += 1
                    r = discover(c, 4, 60, 10**8, learn, tmp)
                    a["infeasible"] += not plans
                    a["root_agree"] += (r.get("status") == "model_infeasible") == (not plans)
                    if not plans or r.get("status") != "ok":
                        continue
                    T = {x for x in D.truth_mipa(c, plans) if len(x) <= 4}
                    F = rel_set(r)
                    a["true"] += len(T)
                    a["found"] += len(F)
                    a["missed"] += len(T - F)
                    a["false"] += len(F - T)
                    a["complete"] += r["complete_rank"] == 4
                    a["bad_witness"] += sum(not witnesses_ok(c, x) for x in r["relations"])
        report["small"] = agg
        print("SMALL", json.dumps(agg, indent=1), flush=True)
        save()

    if PHASE in ("all", "medium"):
        rows = []
        for n in (12, 16, 20, 24, 32, 40, 60):
            base = t50_of(n)
            for dt in (0.0, 0.1, 0.2):
                t = round(base + dt, 2)
                got = skipped = unknown_root = 0
                for s in range(20):
                    if got == 2 or unknown_root == 3:
                        break
                    seed = 30000 + 1000 * n + 100 * int(dt * 10) + s
                    c = G.unplanted_model(seed, n, M_OF[n], t)
                    r = discover(c, 4, 120, 2_000_000, True, tmp)
                    st = r.get("status")
                    if st == "model_infeasible":
                        skipped += 1
                        continue
                    if st != "ok":
                        unknown_root += 1
                        rows.append(dict(n=n, m=M_OF[n], t=t, seed=seed, status=st, wall=r["wall"]))
                        continue
                    got += 1
                    rels = r["relations"]
                    bad = sum(not witnesses_ok(c, x) for x in rels)
                    arith, need = 0, []
                    for x in rels:
                        S = [tuple(e) for e in x["elements"]]
                        if D.explain(c, S)["type"] in ("resource", "nogood"):
                            arith += 1
                        else:
                            need.append(S)
                    sample = need if len(need) <= 400 else random.Random(0).sample(need, 400)
                    zero = unfinished = refuted = 0
                    for S in sample:
                        z = hcount(c, S, tmp, 5_000_000)
                        if z is None:
                            unfinished += 1
                        elif z == 0:
                            zero += 1
                        else:
                            refuted += 1
                    row = dict(n=n, m=M_OF[n], t=t, seed=seed, status="ok", options=r["options"],
                               complete_rank=r["complete_rank"], timed_out=r["timed_out"], unknown=r["unknown"],
                               seconds=r["seconds"], relations=len(rels),
                               by_rank={k: sum(x["rank"] == k for x in rels) for k in range(1, 5)},
                               why={w: sum(x["why"] == w for x in rels) for w in ("resource", "nogood", "search")},
                               oracle_calls=r["oracle_calls"], learned_hits=r["learned_hits"],
                               bad_witnesses=bad, arithmetic_confirmed=arith, search_relations=len(need),
                               hcount_sampled=len(sample), hcount_zero=zero, hcount_unfinished=unfinished,
                               hcount_refuted=refuted, levels=r["levels"],
                               relation_list=[[x["elements"], x["why"]] for x in rels])
                    rows.append(row)
                    print("MEDIUM", json.dumps({k: v for k, v in row.items() if k not in ("levels", "relation_list")}), flush=True)
                rows.append(dict(n=n, m=M_OF[n], t=t, summary=True, feasible_used=got, infeasible_skipped=skipped,
                                 unknown_root=unknown_root))
                print("MEDIUM-SUMMARY", n, t, got, skipped, unknown_root, flush=True)
                report["medium"] = rows
                save()
