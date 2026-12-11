"""Minimal runnable counterexamples for ADV-CERT-001 and ADV-CERT-002 (R37 multiway audit).

    python -I -B adv_cert_001_002.py BUNDLE_DIR        -> ADV-CERT-001
    python -I -B -O adv_cert_001_002.py BUNDLE_DIR     -> ADV-CERT-002
"""
import itertools
import sys

sys.path.insert(0, sys.argv[1])
from r126_ragged import make  # noqa: E402
from r137_multiway import Multiway  # noqa: E402
from r120_bnb import dom, bits  # noqa: E402
from r108_diverse import verify  # noqa: E402
import random  # noqa: E402

c, _ = make(5, 5, 163721, "dense", True)          # seed 0 of the R37 small campaign
r = random.Random(0)
d = tuple(r.randrange(1, v + 1) for v in dom(c))
E = Multiway(c, d, 8)
a = E.solve(2)
true = sum(verify(c, p) for p in itertools.product(*(bits(x) for x in d)))
domain_total = 1
for x in d:
    domain_total *= x.bit_count()
print("honest result: lower", a["lower"], "upper", a["upper"], "total", a["total"],
      "| domain size", domain_total, "| true count", true)

# ADV-CERT-001: shrink the declared total and the upper bound together.
forged = dict(a, total=a["total"] - 1, upper=a["upper"] - 1)
if __debug__:
    print("ADV-CERT-001 forged [lower, upper] =", [forged["lower"], forged["upper"]],
          "audit accepts:", E.audit(forged), "| true count", true,
          "-> accepted bound excludes the true count" if not forged["lower"] <= true <= forged["upper"] else "")
else:
    # ADV-CERT-002: every check in audit() is an assert, so python -O removes them all.
    junk = dict(a, lower=10**6, upper=-5, proof=[["F", list(E.roots)]], front=[])
    print("ADV-CERT-002 under python -O: audit accepts lower=10**6, upper=-5:", E.audit(junk))
