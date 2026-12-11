"""Audit comparison for SC-01 R02-R04 (stdlib only; run with python -I compare.py).

Checks, without any solver:
1. Every recorded reference / completed search value / lower bound in R04 against the
   independent C# exact oracle (oracle-r04-results.csv).
2. The 2026-12-11 re-run (../../Reproduction/2026-12-11/) against the committed R02-R04 results.
Assertions are the checks; do not run with -O.
"""
import csv
import json
from pathlib import Path

HERE = Path(__file__).parent
ROOT = HERE.parents[2]
RERUN = HERE.parents[1] / "Reproduction" / "2026-12-11"
MODES = ["fractional", "integer", "dom", "adaptive"]


def load(path):
    with open(path, newline="", encoding="utf-8") as f:
        return {r["case"]: r for r in csv.DictReader(f)}


oracle = load(HERE / "oracle-r04-results.csv")
assert len(oracle) == 64 and all(r["verified"] == "True" for r in oracle.values())
opt = {c: (int(r["z"]) if r["status"] == "optimal" else None) for c, r in oracle.items()}

# 1. Committed R04 vs oracle.
r04 = load(ROOT / "R04" / "r04-results.csv")
assert set(r04) == set(oracle)
for c, r in r04.items():
    z = opt[c]
    if r["reference"] not in ("", "unknown"):
        assert int(r["reference"]) == z, (c, "reference")
    if r["reference"] == "":
        assert z is None, (c, "infeasible reference")
    for k in ["lb1", "lb2", "lb3", "cert"]:
        if r[k] not in ("", "None") and z is not None:
            assert int(r[k]) <= z, (c, k)
    for m in MODES:
        if r[m + "_status"] == "optimal":
            assert int(r[m + "_z"]) == z, (c, m)
        if r[m + "_z"] and z is not None:
            assert int(r[m + "_z"]) >= z, (c, m, "below optimum")
pending = [c for c, r in r04.items() if r["reference"] == "unknown"]
print("R04 vs oracle: 0 violations; previously pending:", {c: opt[c] for c in pending})

# 2. Re-run vs committed: values that must not depend on wall-clock time.
a = load(ROOT / "R02" / "multi-results.csv")
b = load(RERUN / "r02-multi-results.csv")
for c in a:
    for k in ["fifo", "spt", "edd", "wspt", "atc"] + [s + "_z" for s in ["cp_sat", "scip", "cbc", "highs"]]:
        assert a[c][k] == b[c][k], (c, k)
print("R02 re-run: all objective values identical")

a = load(ROOT / "R03" / "r03-results.csv")
b = load(RERUN / "r03-results.csv")
for c in a:
    for m in ["individual", "capacity"]:
        assert a[c][m + "_root"] == b[c][m + "_root"], (c, m)
        for x in (a[c], b[c]):
            if x[m + "_status"] == "optimal":
                assert int(x[m + "_z"]) == opt[c], (c, m)
print("R03 re-run: root bounds identical; every optimal value equals the oracle")

a = load(ROOT / "R04" / "r04-results.csv")
b = load(RERUN / "r04-results.csv")
for c in a:
    for k in ["lb1", "lb2", "lb3", "cert"]:
        assert a[c][k] == b[c][k], (c, k)
    for m in MODES:
        if b[c][m + "_status"] == "optimal":
            assert int(b[c][m + "_z"]) == opt[c], (c, m)
v = json.loads((RERUN / "r04-verification.json").read_text())
assert v == {"certificates": 61, "column_inequalities": 25595, "plans": 250}
print("R04 re-run: LB1/LB2/LB3/certificates identical; verifier", v)
