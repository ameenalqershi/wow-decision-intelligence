"""Non-mutating reproduction checks against archived fixtures. Run without -O."""
import itertools
import json
import random
from pathlib import Path
from r126_ragged import make
from r135_propagation import reorder
from r136_index import Index
from r137_multiway import Multiway
from r137_weighted import augment
from r120_bnb import dom, bits
from r108_diverse import verify
from r109_global import fingerprint

P = Path(__file__).resolve().parent

def run():
    result = []
    old = json.loads((P / "r136-index-results.json").read_text())
    for n, seed, m in [(24, 8113, 6), (32, 8114, 6)]:
        c, _ = make(n, m, seed, "dense", True)
        expected = next(r for r in old["rows"] if r["n"] == n)
        assert fingerprint(c) == expected["model"]
        z, _ = reorder(c)
        engine = Index(z)
        a, witness, _ = engine.count(dom(z), 20)
        assert a == expected["assignments"] == engine.raw_count(dom(z), 25)
        assert witness is not None and verify(z, witness)
        result.append({"round": "R36", "operations": n, "exact_assignments": a, "comparison": "pass"})
    for s in range(8):
        c, _ = make(5+s%3, 5, 19881+s, "dense", True)
        d = dom(c)
        z, _ = augment(c)
        expected = sum(verify(c,p) for p in itertools.product(*(bits(v) for v in d)))
        for model in (c,z):
            engine = Multiway(model,d,8)
            r = engine.solve(3)
            assert engine.audit(r)
            assert r["lower"] == r["upper"] == expected
    result.append({"round": "R37", "small_models": 8, "independent_brute_comparisons": 16, "comparison": "pass"})
    c, _ = make(250,100,173901,"dense",False)
    expected = json.loads((P/"r137-multiway-results.json").read_text())
    row = next(r for r in expected["rows"] if r["n"] == 250 and r["query"] == 2)
    proof = json.loads((P/"r137-250-173901-2-proof.json").read_text())
    assert fingerprint(c) == row["model"] == proof["model"]
    d = tuple(proof["domain"])
    z,_ = augment(c)
    engine = Multiway(z,d,16)
    r = engine.solve(5,8000)
    assert engine.audit(r)
    assert r["lower"] == r["upper"] == 0
    assert r["total"] == row["total"]
    result.append({"round":"R37", "operations":250, "total_excluded":str(r["total"]), "nodes":r["visited"], "comparison":"pass"})
    print(json.dumps(result, indent=2))

if __name__ == "__main__":
    if not __debug__:
        raise RuntimeError("Assertions must be enabled")
    run()
