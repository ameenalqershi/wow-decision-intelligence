"""ADV-R01-E8: independent re-check of the R10.19 counts (feasible / minimal infeasible /
maximal feasible subsets) with the C# counter R19Count.

    python -I -B adv_r01_r19_check.py BUNDLE_DIR R19COUNT_EXE OUT_JSON

1. R19Count vs a from-scratch Python brute force on 60 random instances.
2. Provenance: the archived r119-ref-{30,32,34}.txt equal r119_bounds.make(n, 50, 819+n, 'mixed').
3. R19Count on n = 20..34 vs the counts archived in r119-compressed.log / r119-bitset-results.json.
"""
import itertools
import json
import random
import subprocess
import sys
import tempfile
from pathlib import Path

BUNDLE, EXE, OUT = Path(sys.argv[1]), sys.argv[2], Path(sys.argv[3])


def write(path, A, b):
    m, n = len(A), len(A[0])
    lines = [f"{n} {m}", " ".join(map(str, b))] + [" ".join(str(A[r][j]) for r in range(m)) for j in range(n)]
    path.write_text("\n".join(lines) + "\n")


def brute(A, b):
    m, n = len(A), len(A[0])
    ok = {}
    for mask in range(1 << n):
        ok[mask] = all(sum(A[r][j] for j in range(n) if mask >> j & 1) <= b[r] for r in range(m))
    F = sum(ok.values())
    M = sum(1 for s, v in ok.items() if not v and all(ok[s ^ (1 << j)] for j in range(n) if s >> j & 1))
    X = sum(1 for s, v in ok.items() if v and all(not ok[s | (1 << j)] for j in range(n) if not s >> j & 1))
    return F, M, X


def run(path):
    return json.loads(subprocess.run([EXE, str(path)], capture_output=True, text=True, check=True).stdout)


report = {}
rng = random.Random(1919)
with tempfile.TemporaryDirectory() as tmp:
    tmp = Path(tmp)
    dis = []
    for t in range(60):
        n, m = rng.randint(4, 14), rng.randint(1, 6)
        A = [[rng.randint(0, 20) for _ in range(n)] for _ in range(m)]
        b = [rng.randint(0, sum(row)) for row in A]
        write(tmp / "s.txt", A, b)
        got = run(tmp / "s.txt")
        if (got["F"], got["M"], got["X"]) != brute(A, b):
            dis.append(dict(t=t, got=got, brute=brute(A, b)))
    report["brute_differential"] = dict(instances=60, disagreements=len(dis), examples=dis[:3])
    print("brute", report["brute_differential"], flush=True)

    sys.path.insert(0, str(BUNDLE))
    from r119_bounds import make  # noqa: E402
    archived = {}
    for line in (BUNDLE / "r119-compressed.log").read_text().splitlines():
        if line.startswith("{"):
            r = json.loads(line)
            if r.get("status") == "complete":
                archived[r["n"]] = list(map(int, r["counts"]))
    for r in json.loads((BUNDLE / "r119-bitset-results.json").read_text())["rows"]:
        if r.get("status") == "complete":
            archived.setdefault(r["n"], list(map(int, r["counts"])))
    rows = []
    for n, m in [(20, 5), (24, 10), (28, 20), (30, 50), (32, 50), (34, 50)]:
        A, b = make(n, m, 819 + n, "mixed")
        A, b = A.tolist(), b.tolist()
        f = tmp / f"n{n}.txt"
        write(f, A, b)
        ref = BUNDLE / f"r119-ref-{n}.txt"
        same_file = ref.exists() and ref.read_text().split() == f.read_text().split()
        got = run(f)
        claim = archived.get(n)
        rows.append(dict(n=n, m=m, provenance_matches_ref_file=same_file if ref.exists() else "no ref file",
                         independent=[got["F"], got["M"], got["X"]], archived=claim,
                         match=claim == [got["F"], got["M"], got["X"]], ms=got["ms"]))
        print(rows[-1], flush=True)
    report["r119_rows"] = rows
OUT.write_text(json.dumps(report, indent=1))
