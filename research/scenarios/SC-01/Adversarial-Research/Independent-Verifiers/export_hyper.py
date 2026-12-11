"""Export SC-01 R36/R37 hypergraph models and query domains to neutral JSON for HCount.

Run from Research-R05-R37 (uses its generator only to rebuild the archived models):
    python -I ../oracle/export_hyper.py OUTDIR
Every exported model is checked against the archived SHA-256 model fingerprint.
"""
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path.cwd()))
from r126_ragged import make  # noqa: E402
from r120_bnb import dom  # noqa: E402
from r109_global import fingerprint  # noqa: E402

out = Path(sys.argv[1])
out.mkdir(parents=True, exist_ok=True)
M = {(24, 8113): 6, (32, 8114): 6, (60, 7114): 15, (60, 173711): 20, (250, 173901): 100, (1000, 174651): 200}
cache = {}


def model(n, seed):
    if (n, seed) not in cache:
        cache[n, seed] = make(n, M[n, seed], seed, "dense", n <= 60)[0]
    return cache[n, seed]


def export(c, d, name, meta):
    rows, caps, nog = c
    keys = sorted(caps, key=repr)
    ix = {k: i for i, k in enumerate(keys)}
    (out / f"{name}.json").write_text(json.dumps(dict(
        name=name, fingerprint=fingerprint(c), caps=[caps[k] for k in keys],
        rows=[[{str(ix[k]): v for k, v in o.items()} for o in r] for r in rows],
        nogoods=[[[i, sorted(a)] for i, a in cl] for cl in nog],
        domain=[[j for j in range(len(rows[i])) if d[i] >> j & 1] for i in range(len(rows))])))
    return dict(name=name, **meta)


manifest = []
for n, seed in [(24, 8113), (32, 8114)]:
    c = model(n, seed)
    manifest.append(export(c, dom(c), f"r36-n{n}", {}))
for f, kind in [("r137-multiway-results.json", "multiway"), ("r137-weighted-results.json", "weighted")]:
    for r in json.load(open(f))["rows"]:
        k = r.get("kind", "paired")
        pf = (f"r137-{r['n']}-{r['seed']}-{r['query']}-proof.json" if kind == "multiway"
              else f"r137-weighted-{r['n']}-{r['seed']}-{k}-{r['query']}-proof.json")
        pr = json.load(open(pf))
        c = model(int(r["n"]), int(r["seed"]))
        assert fingerprint(c) == pr["model"], pf
        manifest.append(export(c, tuple(pr["domain"]), pf.replace("-proof.json", ""),
                               dict(lower=r["lower"], upper=r["upper"], total=r["total"], row=f"{kind}/{k}")))
(out / "manifest.json").write_text(json.dumps(manifest, indent=1))
print(len(manifest), "models exported")
