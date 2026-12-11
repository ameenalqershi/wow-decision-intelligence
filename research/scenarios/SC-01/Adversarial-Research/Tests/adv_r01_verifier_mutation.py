"""ADV-R01-E4: do the shared verifiers reject wrong evidence?

Usage (from any folder; nothing is written into the bundle):
    python -I adv_r01_verifier_mutation.py BUNDLE_DIR HCOUNT_EXE OUT_JSON

Criterion: a checker is sound when every piece of evidence it ACCEPTS states something
true. A mutated proof that happens to stay valid may be accepted; a mutated proof whose
conclusion is false must be rejected. Ground truth comes from brute_truth() below, a
from-scratch enumeration that shares no code with the bundle.
"""
import itertools
import json
import random
import subprocess
import sys
import tempfile
from pathlib import Path

BUNDLE, HCOUNT, OUT = Path(sys.argv[1]), sys.argv[2], Path(sys.argv[3])
sys.path.insert(0, str(BUNDLE))
import r108_diverse as R108  # noqa: E402
import r113_weighted as R113  # noqa: E402
import r126_ragged as R126  # noqa: E402
import r137_multiway as R137  # noqa: E402


# ---------- independent ground truth (written for this audit) ----------
def feasible(c, plan):
    rows, cap, nog = c
    load = {}
    for i, j in enumerate(plan):
        for k, v in rows[i][j].items():
            load[k] = load.get(k, 0) + v
    for k, v in load.items():
        if v > cap[k]:
            return False
    for clause in nog:
        if all(plan[i] in a for i, a in clause):
            return False
    return True


def brute_truth(c, domain=None):
    """domain: list of option lists. Returns (#feasible plans, set of (op, option) used)."""
    rows = c[0]
    domain = domain or [list(range(len(r))) for r in rows]
    n, used = 0, set()
    for plan in itertools.product(*domain):
        if feasible(c, plan):
            n += 1
            used.update(enumerate(plan))
    return n, used


def small_models(count, rng):
    out = []
    for t in range(count):
        kind = t % 3
        if kind == 0:
            prof = R108.PROFILES[t % len(R108.PROFILES)]
            c = R108.gen(4 + t % 2, 50000 + t, prof, True, t)
        elif kind == 1:
            c, _ = R126.make(5 + t % 3, 4, 60000 + t, "dense", True)
        else:
            c = random_model(rng, 5 + t % 2)
        out.append(c)
    return out


def random_model(rng, n):
    """Independent generator: ragged options, dense random loads, tight caps,
    nogoods of order 1..4, no planted feasible plan."""
    m = rng.randint(2, 5)
    rows = [[{("r", a): rng.randint(0, 9) for a in range(m) if rng.random() < .8}
             for _ in range(rng.randint(1, 4))] for _ in range(n)]
    caps = {("r", a): rng.randint(5, 9 * n // 2) for a in range(m)}
    nog = []
    for _ in range(rng.randint(0, 4)):
        ops = rng.sample(range(n), rng.randint(1, min(4, n)))
        nog.append(tuple((i, frozenset(rng.sample(range(len(rows[i])), rng.randint(1, len(rows[i])))))
                         for i in ops))
    return rows, caps, nog


report = {}
rng = random.Random(20261211)
models = small_models(240, rng)

# ---------- T1: r108_diverse.verify vs independent feasibility, every plan ----------
plans = dis = 0
for c in models:
    for plan in itertools.product(*(range(len(r)) for r in c[0])):
        plans += 1
        dis += R108.verify(c, plan) != feasible(c, plan)
report["T1_verify_differential"] = dict(models=len(models), plans=plans, disagreements=dis)
print("T1", report["T1_verify_differential"], flush=True)


# ---------- T2: propagation proof replay (r108_diverse.certificate) under mutation ----------
def mutate_proof(c, proof, r):
    rows, cap, nog = c
    proof = [list(s) for s in proof]
    keys = list(cap)
    kind = r.choice(["add_option", "swap_key", "drop_first", "to_overload", "nogood_extra", "cap_up"])
    c2 = c
    if kind == "drop_first" and len(proof) > 1:
        proof = proof[1:]
    elif kind == "add_option":
        caps_steps = [s for s in proof if s[0] == "capacity"]
        if caps_steps:
            s = r.choice(caps_steps)
            i = r.randrange(len(rows))
            s[2] = list(s[2]) + [(i, r.randrange(len(rows[i])))]
    elif kind == "swap_key":
        caps_steps = [s for s in proof if s[0] in ("capacity", "overload")]
        if caps_steps:
            r.choice(caps_steps)[1] = r.choice(keys)
    elif kind == "to_overload":
        caps_steps = [s for s in proof if s[0] == "capacity"]
        if caps_steps:
            s = r.choice(caps_steps)
            proof = proof[:proof.index(s)] + [["overload", s[1]]]
    elif kind == "nogood_extra":
        ng = [s for s in proof if s[0] == "nogood"]
        if ng:
            s = r.choice(ng)
            s[3] = sorted(set(s[3]) | {r.randrange(len(rows[s[2]]))})
    elif kind == "cap_up":
        k = r.choice(keys)
        cap2 = dict(cap)
        cap2[k] += r.randint(1, 50)
        c2 = (rows, cap2, nog)
    return kind, c2, [tuple(s) for s in proof]


acc = rej = unsound = tried = 0
examples = []
for t, c in enumerate(models):
    d, proof, bad = R108.propagate(c)
    if not proof:
        continue
    r = random.Random(t)
    for _ in range(6):
        kind, c2, p2 = mutate_proof(c, proof, r)
        tried += 1
        try:
            dd, infeasible, _ = R108.certificate(c2, p2)
        except (AssertionError, KeyError, ValueError, IndexError):
            rej += 1
            continue
        acc += 1
        worlds, used = brute_truth(c2)
        removed = {(i, j) for i in range(len(c2[0])) for j in range(len(c2[0][i])) if j not in dd[i]}
        wrong = (infeasible and worlds > 0) or bool(removed & used)
        if wrong:
            unsound += 1
            if len(examples) < 3:
                examples.append(dict(model=t, mutation=kind))
report["T2_propagation_certificate"] = dict(mutated=tried, rejected=rej, accepted=acc,
                                            accepted_but_false=unsound, examples=examples)
print("T2", report["T2_propagation_certificate"], flush=True)

# ---------- T3: weighted infeasibility certificate (r113_weighted.check) ----------
acc = rej = unsound = tried = base_ok = 0
for t, c in enumerate(models):
    rows, cap, nog = c
    r = random.Random(1000 + t)
    d = [set(r.sample(range(len(x)), r.randint(1, len(x)))) for x in rows]
    got = R113.cert(c, d, 1)
    weights = []
    if got:
        base_ok += 1
        weights.append(("as_found", got[0], c, d))
    nrows = len(cap) + len(nog)
    for _ in range(4):  # random weight vectors and mutated models / domains
        w = {r.randrange(nrows): r.randint(1, 5) for _ in range(r.randint(1, 3))}
        weights.append(("random_weights", w, c, d))
    if got:
        w = dict(got[0])
        k = r.choice(list(w))
        w[k] += r.randint(1, 3)
        weights.append(("weight_bump", w, c, d))
        keys = list(cap)
        cap2 = dict(cap)
        cap2[r.choice(keys)] += r.randint(1, 20)
        weights.append(("cap_up", got[0], (rows, cap2, nog), d))
        d2 = [set(range(len(x))) for x in rows]
        weights.append(("domain_widen", got[0], c, d2))
    for kind, w, cc, dd in weights:
        tried += 1
        ok, _ = R113.check(cc, dd, w)
        if not ok:
            rej += 1
            continue
        acc += 1
        worlds, _ = brute_truth(cc, [sorted(a) for a in dd])
        unsound += worlds > 0
report["T3_weighted_certificate"] = dict(certificates_found=base_ok, checked=tried, rejected=rej,
                                         accepted=acc, accepted_but_false=unsound)
print("T3", report["T3_weighted_certificate"], flush=True)

# ---------- T4: R37 multiway proof audit under mutation ----------
cases = acc_false = rej = acc_true = 0
found = []
for seed in range(24):
    c, _ = R126.make(5 + seed % 3, 5, 163721 + seed, "dense", True)
    r = random.Random(seed)
    d = tuple(r.randrange(1, v + 1) for v in R137.dom(c))
    E = R137.Multiway(c, d, 8)
    a = E.solve(2)
    assert E.audit(a)
    true_n, _ = brute_truth(c, [R137.bits(x) for x in d])
    for kind in ["flip_I_to_F", "flip_F_to_I", "drop_step", "lower_plus", "upper_minus",
                 "total_and_upper_minus", "total_and_upper_plus", "cap_down"]:
        b = json.loads(json.dumps(a))
        b["proof"] = [list(x) for x in a["proof"]]
        E2 = E
        if kind == "flip_I_to_F":
            ix = [k for k, s in enumerate(b["proof"]) if s[0] == "I"]
            if not ix:
                continue
            b["proof"][ix[0]][0] = "F"
        elif kind == "flip_F_to_I":
            ix = [k for k, s in enumerate(b["proof"]) if s[0] == "F"]
            if not ix:
                continue
            b["proof"][ix[0]][0] = "I"
        elif kind == "drop_step":
            if len(b["proof"]) < 2:
                continue
            del b["proof"][-1]
        elif kind == "lower_plus":
            b["lower"] += 1
        elif kind == "upper_minus":
            b["upper"] -= 1
        elif kind == "total_and_upper_minus":
            if b["upper"] < 1:
                continue
            b["total"] -= 1
            b["upper"] -= 1
        elif kind == "total_and_upper_plus":
            b["total"] += 1
            b["upper"] += 1
        elif kind == "cap_down":
            rows, cap, nog = c
            k = max(cap, key=lambda x: cap[x])
            cap2 = dict(cap)
            cap2[k] = max(0, cap2[k] - 15)
            E2 = R137.Multiway((rows, cap2, nog), d, 8)
            E2.nodes, E2.roots, E2.groups = E.nodes, E.roots, E.groups
        cases += 1
        try:
            ok = E2.audit(b)
        except (AssertionError, KeyError, IndexError, TypeError):
            ok = False
        if not ok:
            rej += 1
            continue
        tn = true_n if E2 is E else brute_truth(E2.c, [R137.bits(x) for x in d])[0]
        if b["lower"] <= tn <= b["upper"]:
            acc_true += 1
        else:
            acc_false += 1
            if len(found) < 5:
                found.append(dict(seed=seed, mutation=kind, claimed=[b["lower"], b["upper"]], true=tn,
                                  domain_total=a["total"], mutated_total=b["total"]))
report["T4_r137_audit"] = dict(mutations=cases, rejected=rej, accepted_still_true=acc_true,
                               accepted_but_false=acc_false, examples=found)
print("T4", report["T4_r137_audit"], flush=True)


# ---------- T5: HCount (our own counter) vs independent brute force ----------
def to_json(c, domain):
    rows, cap, nog = c
    keys = sorted(cap, key=repr)
    ix = {k: i for i, k in enumerate(keys)}
    return dict(name="t", fingerprint="-", caps=[cap[k] for k in keys],
                rows=[[{str(ix[k]): v for k, v in o.items()} for o in r] for r in rows],
                nogoods=[[[i, sorted(a)] for i, a in cl] for cl in nog], domain=domain)


dis = runs = 0
bad = []
with tempfile.TemporaryDirectory() as tmp:
    for t, c in enumerate(models[:120]):
        r = random.Random(7000 + t)
        domain = [sorted(r.sample(range(len(x)), r.randint(1, len(x)))) for x in c[0]]
        f = Path(tmp) / f"m{t}.json"
        f.write_text(json.dumps(to_json(c, domain)))
        res = json.loads(subprocess.run([HCOUNT, str(f)], capture_output=True, text=True, check=True).stdout)
        truth, _ = brute_truth(c, domain)
        runs += 1
        if int(res["feasible"]) != truth:
            dis += 1
            bad.append(dict(model=t, hcount=res["feasible"], truth=truth))
report["T5_hcount_differential"] = dict(models=runs, disagreements=dis, examples=bad[:5])
print("T5", report["T5_hcount_differential"], flush=True)

OUT.write_text(json.dumps(report, indent=1, default=str))
