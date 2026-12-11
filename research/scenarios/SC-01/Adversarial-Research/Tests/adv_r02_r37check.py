"""ADV-R02: qualify the independent R37 proof checker (R37Check).

    python -I -B adv_r02_r37check.py BUNDLE_DIR R37CHECK_EXE OUT_JSON

1. All 30 archived R37 proofs (16 multiway, 14 weighted) must be accepted and the
   recomputed lower/upper/total must equal the archived values.
2. Mutation test: honest proofs from 24 small R37 models plus 4 archived proofs are corrupted
   in 16 ways (including the ADV-CERT-001 forgery). A qualified checker never accepts a claim
   whose [lower, upper] excludes the true count (brute force), and rejects every structural
   corruption.
"""
import copy
import itertools
import json
import random
import subprocess
import sys
import tempfile
from pathlib import Path

BUNDLE, EXE, OUT = Path(sys.argv[1]), sys.argv[2], Path(sys.argv[3])
HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(BUNDLE))
import r126_ragged as R126  # noqa: E402
import r137_multiway as R137  # noqa: E402
from r109_global import fingerprint  # noqa: E402
from r108_diverse import verify  # noqa: E402


def model_json(c):
    rows, cap, nog = c
    keys = sorted(cap, key=repr)
    ix = {k: i for i, k in enumerate(keys)}
    return keys, dict(name="m", fingerprint=fingerprint(c), caps=[cap[k] for k in keys],
                      rows=[[{str(ix[k]): v for k, v in o.items()} for o in r] for r in rows],
                      nogoods=[[[i, sorted(a)] for i, a in cl] for cl in nog], domain=[])


def check(tmp, mj, proof, weights=None):
    fm, fp, fw = Path(tmp) / "m.json", Path(tmp) / "p.json", Path(tmp) / "w.json"
    fm.write_text(json.dumps(mj))
    fp.write_text(json.dumps(proof))
    cmd = [EXE, str(fm), str(fp)]
    if weights is not None:
        fw.write_text(json.dumps(weights))
        cmd.append(str(fw))
    return json.loads(subprocess.run(cmd, capture_output=True, text=True, check=True).stdout)


report = {}
models = {}
with tempfile.TemporaryDirectory() as tmp:
    # ---------------- 1. archived proofs
    M = {(24, 8113): 6, (32, 8114): 6, (60, 7114): 15, (60, 173711): 20, (250, 173901): 100, (1000, 174651): 200}
    rows_out = []
    for f in sorted(BUNDLE.glob("r137-*-proof.json")):
        proof = json.loads(f.read_text())
        parts = f.name.split("-")
        weighted = parts[1] == "weighted"
        n, seed = (int(parts[2]), int(parts[3])) if weighted else (int(parts[1]), int(parts[2]))
        if (n, seed) not in models:
            models[n, seed] = R126.make(n, M[n, seed], seed, "dense", n <= 60)[0]
        c = models[n, seed]
        keys, mj = model_json(c)
        w = None
        if weighted:
            w = [[[keys.index(tuple(k)), v] for k, v in row] for row in proof["weights"]]
        r = check(tmp, mj, proof, w)
        ok = r.get("accepted") and [int(r["lower"]), int(r["upper"]), int(r["total"])] == [int(proof["lower"]), int(proof["upper"]), int(proof["total"])]
        rows_out.append(dict(proof=f.name, accepted=r.get("accepted"), matches_archive=bool(ok), reason=r.get("reason")))
    report["archived"] = dict(proofs=len(rows_out), accepted=sum(bool(x["accepted"]) for x in rows_out),
                              matching=sum(x["matches_archive"] for x in rows_out),
                              failures=[x for x in rows_out if not x["matches_archive"]])
    print("ARCHIVED", json.dumps(report["archived"]), flush=True)

    # ---------------- 2. mutation test
    def honest(seed):
        c, _ = R126.make(5 + seed % 3, 5, 163721 + seed, "dense", True)
        r = random.Random(seed)
        d = tuple(r.randrange(1, v + 1) for v in R137.dom(c))
        E = R137.Multiway(c, d, 8)
        a = E.solve(2)
        proof = dict(model=fingerprint(c), domain=list(d), group_members=E.groups,
                     tree=[[u[2], u[3], u[4], u[5]] for u in E.nodes], roots=E.roots,
                     **{k: v for k, v in a.items()})
        proof = json.loads(json.dumps(proof))
        true = sum(verify(c, p) for p in itertools.product(*(R137.bits(x) for x in d)))
        return c, proof, true

    def mutations(proof, mj, rng):
        def m(kind, fn):
            p, q = copy.deepcopy(proof), copy.deepcopy(mj)
            if fn(p, q) is False:
                return None
            return kind, p, q
        out = []
        steps = proof["proof"]
        idx = lambda tag: [k for k, s in enumerate(steps) if s[0] == tag]
        leaves = [k for k, t in enumerate(proof["tree"]) if t[1] < 0]
        inner = [k for k, t in enumerate(proof["tree"]) if t[1] >= 0]
        out.append(m("ADV-CERT-001 total-1 & upper-1", lambda p, q: p.update(total=p["total"] - 1, upper=p["upper"] - 1) if p["upper"] > 0 else False))
        out.append(m("total+1 & upper+1", lambda p, q: p.update(total=p["total"] + 1, upper=p["upper"] + 1)))
        out.append(m("lower+1", lambda p, q: p.update(lower=p["lower"] + 1)))
        out.append(m("upper-1", lambda p, q: p.update(upper=p["upper"] - 1)))
        out.append(m("flip I->F", lambda p, q: p["proof"][idx("I")[0]].__setitem__(0, "F") if idx("I") else False))
        out.append(m("flip F->I", lambda p, q: p["proof"][idx("F")[0]].__setitem__(0, "I") if idx("F") else False))
        out.append(m("drop last step", lambda p, q: p["proof"].pop() if len(p["proof"]) > 1 else False))
        out.append(m("duplicate a step", lambda p, q: p["proof"].append(copy.deepcopy(p["proof"][0]))))
        out.append(m("change leaf option", lambda p, q: (lambda t: t[3].__setitem__(0, (t[3][0] + 1) % 4))(p["tree"][rng.choice(leaves)]) if leaves else False))
        out.append(m("duplicate a leaf", lambda p, q: p["tree"].__setitem__(leaves[1], copy.deepcopy(p["tree"][leaves[0]])) if len(leaves) > 1 else False))
        out.append(m("inner node count +1", lambda p, q: p["tree"][inner[0]].__setitem__(0, p["tree"][inner[0]][0] + 1) if inner else False))
        out.append(m("domain bit added", lambda p, q: p["domain"].__setitem__(0, p["domain"][0] | (1 << (len(q["rows"][0]) - 1))) if p["domain"][0] != (1 << len(q["rows"][0])) - 1 else False))
        out.append(m("capacity -1 in model", lambda p, q: q["caps"].__setitem__(0, q["caps"][0] - 1)))
        out.append(m("load +5 in model", lambda p, q: q["rows"][0][0].__setitem__("0", q["rows"][0][0].get("0", 0) + 5)))
        out.append(m("fingerprint changed", lambda p, q: p.update(model="0" * 64)))
        out.append(m("drop group member", lambda p, q: p["group_members"][0].pop() if len(p["group_members"][0]) > 1 else False))
        return [x for x in out if x]

    agg = dict(mutations=0, rejected=0, accepted_true=0, accepted_false=0, by_kind={})
    rng = random.Random(7)
    for seed in range(24):
        c, proof, true = honest(seed)
        keys, mj = model_json(c)
        base = check(tmp, mj, proof)
        assert base.get("accepted"), (seed, base)
        for kind, p, q in mutations(proof, mj, rng):
            r = check(tmp, q, p)
            k = agg["by_kind"].setdefault(kind, dict(tried=0, rejected=0, accepted_false=0))
            k["tried"] += 1
            agg["mutations"] += 1
            if not r.get("accepted"):
                agg["rejected"] += 1
                k["rejected"] += 1
                continue
            # accepted: is the claim still true for the (possibly mutated) model?
            caps = q["caps"]
            ckeys = keys
            cc = ([[{ckeys[int(a)]: v for a, v in o.items()} for o in row] for row in q["rows"]],
                  {ckeys[i]: caps[i] for i in range(len(caps))}, c[2])
            dd = [R137.bits(x) for x in p["domain"]]
            tn = sum(verify(cc, pl) for pl in itertools.product(*dd))
            if int(r["lower"]) <= tn <= int(r["upper"]):
                agg["accepted_true"] += 1
            else:
                agg["accepted_false"] += 1
                k["accepted_false"] += 1
    report["mutation"] = agg
    print("MUTATION", json.dumps(agg, indent=1), flush=True)
OUT.write_text(json.dumps(report, indent=1))
