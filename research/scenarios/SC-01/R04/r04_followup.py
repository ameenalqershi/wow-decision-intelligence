import json,csv,concurrent.futures
from pathlib import Path
P=Path(__file__).parent
R02=P if (P/'multi_solver.py').exists() else P.parent/'R02'
exec((R02/'multi_solver.py').read_text().split("print('ORTools'")[0].replace('m.SetTimeLimit(2000)','m.SetTimeLimit(10000)'))
cs={c['id']:c for c in json.loads((P/'r04-cases.json').read_text())}; ids=[r['case'] for r in csv.DictReader((P/'r04-results.csv').open()) if r['reference']=='unknown']
def solve(k):
 st,z,lb,ms,s=mip(cs[k],'SCIP');return dict(case=k,status=st,z=z,bound=lb,ms=ms,starts=s)
with concurrent.futures.ThreadPoolExecutor(max_workers=3) as pool: out=list(pool.map(solve,ids))
(P/'r04-reference-followup.json').write_text(json.dumps(out,indent=2));print(json.dumps(out))
