#!/usr/bin/env python3
"""Aggregate the phase-7 horizon/stability study (horizon-p7*.jsonl): per policy and horizon L, mean over seeds of
profit (accrual), profit + stock at cost, profit + common continuation (equal terminal conditions), min cash, nervousness,
relative to the departmental rule on the same seed. Usage: analyze_horizon.py file.jsonl [file2.jsonl ...]
Later files override earlier ones for the same (policy, seed) (code changed for re-run policies)."""
import gzip, json, sys
from collections import defaultdict

runs = {}
for path in sys.argv[1:]:
    for line in (gzip.open(path, "rt") if path.endswith(".gz") else open(path)):
        if line.startswith('RUN '):
            r = json.loads(line[4:]); runs[(r['policy'], r['seed'])] = r
rule = {s: r for (p, s), r in runs.items() if p == 'rule'}
policies = sorted({p for p, _ in runs}, key=lambda p: (p != 'rule', p))
Ls = [1, 4, 13, 26, 52]

def ev(r, L):
    return next((e for e in r['evals'] if e['l'] == L), None)

print('| policy | seeds | ' + ' | '.join(f'L={L} cont. Δ% / accrual Δ%' for L in Ls) + ' | min cash (52w) | weeks < reserve | nervousness | fallbacks | unverified | decision s |')
print('|' + '---|' * (len(Ls) + 8))
for p in policies:
    seeds = sorted(s for (q, s) in runs if q == p and s in rule)
    cells = []
    for L in Ls:
        dc, da = [], []
        for s in seeds:
            e, b = ev(runs[(p, s)], L), ev(rule[s], L)
            if e and b:
                dc.append(100 * (e['profitWithContinuation'] - b['profitWithContinuation']) / abs(b['profitWithContinuation']))
                da.append(100 * (e['profit'] - b['profit']) / max(1, abs(b['profit'])))
        cells.append(f'{sum(dc)/len(dc):+.1f} / {sum(da)/len(da):+.1f}' if dc else '–')
    e52 = [ev(runs[(p, s)], 52) for s in seeds]
    e52 = [e for e in e52 if e]
    mc = min(e['minCash'] for e in e52) if e52 else None
    wb = sum(e['weeksBelowReserve'] for e in e52) if e52 else None
    nv = sum(e['meanNervousness'] for e in e52) / len(e52) if e52 else None
    fb = sum(runs[(p, s)]['fallbacks'] for s in seeds); un = sum(runs[(p, s)]['unverified'] for s in seeds)
    ds = sum(runs[(p, s)]['decisionMsMean'] for s in seeds) / len(seeds) / 1000
    print(f'| {p} | {len(seeds)} | ' + ' | '.join(cells) + f' | {mc} | {wb} | {nv:.3f} | {fb} | {un} | {ds:.2f} |')
