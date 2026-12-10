import collections,json,time
from pathlib import Path
from ortools.sat.python import cp_model
from r122_bank import make,queries
from r120_bnb import dom,bits
from r108_diverse import verify
from r113_weighted import check
from r109_global import fingerprint
P=Path(__file__).parent
def enumerate_cp(c,ds,seconds=6):
 rows,cap,nog=c;m=cp_model.CpModel();x=[ [m.new_bool_var('') for _ in r] for r in rows ];inc=collections.defaultdict(list)
 for i,r in enumerate(rows):
  m.add_exactly_one(x[i])
  for j,z in enumerate(r):
   for k,v in z.items():inc[k].append(v*x[i][j])
 for k,a in inc.items():m.add(sum(a)<=cap[k])
 for cl in nog:m.add(sum(x[i][j] for i,a in cl for j in a)<=len(cl)-1)
 class Callback(cp_model.CpSolverSolutionCallback):
  def __init__(self):super().__init__();self.n=[0]*len(ds)
  def on_solution_callback(self):
   p=[next(j for j,v in enumerate(r) if self.value(v)) for r in x];assert verify(c,p)
   for k,d in enumerate(ds):
    if all(a>>j&1 for a,j in zip(d,p)):self.n[k]+=1
 s=cp_model.CpSolver();s.parameters.num_search_workers=1;s.parameters.enumerate_all_solutions=True;s.parameters.max_time_in_seconds=seconds;a=Callback();st=s.solve(m,a)
 return s.status_name(st),a.n
def run():
 x=json.load(open(P/'r122-hybrid-results.json'));t=time.perf_counter();total=collections.Counter();manifest=[]
 for r in x:
  n,m,slack=r['n'],r['resources'],r['slack'];c=make(n,m,791+n,slack);ds=list(queries(c,721+n+100000,r['queries']));seen=set()
  for kind in ('bank','hybrid'):
   path=P/f'r122-{kind}-{n}-{slack}-evidence.json'
   for a in json.load(open(path)):
    j=a['query'];d=tuple(a['domain']);assert j not in seen and d==ds[j];seen.add(j)
    if 'witness'in a:assert verify(c,a['witness']) and all(v>>j&1 for v,j in zip(d,a['witness']));total['possible']+=1
    else:assert check(c,[set(bits(v)) for v in d],dict(a['weights']))[0];total['impossible']+=1
  assert len(seen)==r['queries']-r['results'].get('unknown',0)
  manifest.append(dict(n=n,slack=slack,model=fingerprint(c),verified=len(seen)))
 print('REPLAY',dict(total),round((time.perf_counter()-t)*1000,2),flush=True)
 rows=[]
 for r in json.load(open(P/'r122-lazy-results.json')):
  n,m=r['n'],r['resources'];c=make(n,m,441+n,0.0);ds=[dom(c)]+list(queries(c,771+n,16));t=time.perf_counter();st,a=enumerate_cp(c,ds)
  if st=='OPTIMAL':assert a==r['counts']
  else:assert all(v<=u for v,u in zip(a,r['counts']))
  z=dict(n=n,cp_status=st,counts=a,full_match=st=='OPTIMAL',ms=round((time.perf_counter()-t)*1000,2));rows.append(z);print('CP',json.dumps(z),flush=True)
 (P/'r122-audit-results.json').write_text(json.dumps(dict(replay=dict(total),models=manifest,count_reference=rows),indent=2))
if __name__=='__main__':run()
