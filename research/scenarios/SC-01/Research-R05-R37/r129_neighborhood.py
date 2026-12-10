import collections,random,time,json
from pathlib import Path
from ortools.sat.python import cp_model
from r129_column import pool
from r127_industrial import make,physical
from r108_diverse import verify
from r120_bnb import dom
from r109_global import fingerprint
from ortools.linear_solver import pywraplp
import numpy as np
P=Path(__file__).parent
def solve(c,d,seconds=20,seed=1):
 t=time.perf_counter();q=pool(c,d)
 groups,cols,B,ind,vals,starts,owners=q
 S=pywraplp.Solver.CreateSolver('GLOP');eq=[S.Constraint(1,1) for _ in groups];ub=[S.Constraint(-S.infinity(),int(b)) for b in B];x={};r=random.Random(seed)
 # Full continuous master is used here only as a separate diagnostic and rounding guide.
 for j,(p,z) in enumerate(cols):
  a=S.NumVar(0,S.infinity(),'');x[j]=a;eq[owners[j]].SetCoefficient(a,1)
  for k,v in z.items():ub[k].SetCoefficient(a,v)
 S.Minimize(sum(r.random()*v for v in x.values()));S.SetTimeLimit(3500);st=S.Solve()
 if st!=S.OPTIMAL:return None,dict(status='unknown_lp',ms=round((time.perf_counter()-t)*1000,2))
 prob=np.array([max(0,v.solution_value()) for v in x.values()]);hint=[max(js,key=lambda j:prob[j]) for js in groups];frac={g for g,j in enumerate(hint) if prob[j]<1-1e-7}
 initial=len(frac);load=collections.Counter()
 for j in hint:load.update(cols[j][1])
 bad=[k for k,v in load.items() if v>B[k]];owner=collections.defaultdict(set)
 for g,j in enumerate(hint):
  for k in cols[j][1]:owner[k].add(g)
 if not bad:
  p=[v for j in hint for v in cols[j][0]];assert verify(c,p);return p,dict(status='possible',fractional=initial,route='round',ms=round((time.perf_counter()-t)*1000,2))
 attempts=[]
 for attempt in range(5):
  if time.perf_counter()-t>=seconds:break
  selected=set(frac)
  for k in bad:
   js=sorted(owner[k]-selected);selected.update(r.sample(js,min(len(js),2+attempt*3)))
  free=sorted(set(range(len(groups)))-selected);selected.update(r.sample(free,min(len(free),attempt*20)))
  fixed=load.copy()
  for g in selected:fixed.subtract(cols[hint[g]][1])
  if any(v>B[k] for k,v in fixed.items()):
   attempts.append(dict(status='fixed_overload',jobs=len(selected)));continue
  M=cp_model.CpModel();v={};inc=collections.defaultdict(list)
  for g in sorted(selected):
   # Complete local candidate set, selected jobs only; prioritization by LP probability.
   for j in groups[g]:
    a=M.new_bool_var('');v[j]=a
    for k,z in cols[j][1].items():inc[k].append(z*a)
    M.add_hint(a,int(hint[g]==j))
   M.add_exactly_one(v[j] for j in groups[g])
  for k,a in inc.items():M.add(sum(a)<=int(B[k])-fixed[k])
  s=cp_model.CpSolver();s.parameters.num_search_workers=1;s.parameters.max_time_in_seconds=max(.1,min(3.5,seconds-(time.perf_counter()-t)));st=s.solve(M)
  attempts.append(dict(status=s.status_name(st),jobs=len(selected),vars=len(v)))
  if st in (cp_model.OPTIMAL,cp_model.FEASIBLE):
   for g in selected:hint[g]=next(j for j in groups[g] if s.value(v[j]))
   p=[v for j in hint for v in cols[j][0]];assert verify(c,p);return p,dict(status='possible',fractional=initial,initial_overload=len(bad),attempts=attempts,ms=round((time.perf_counter()-t)*1000,2))
 return None,dict(status='unknown',fractional=initial,initial_overload=len(bad),attempts=attempts,ms=round((time.perf_counter()-t)*1000,2))
def run():
 out=[]
 for n,seed in [(1000,2911),(1000,18881)]:
  c,data,_=make(n,seed);p,s=solve(c,dom(c),20,199)
  if p is not None:assert physical(data,p) and verify(c,p)
  row=dict(n=n,seed=seed,model=fingerprint(c),witness=p,**s);out.append(row);print({k:v for k,v in row.items() if k!='witness'},flush=True);(P/'r129-neighborhood-results.json').write_text(json.dumps(out,separators=(',',':')))
if __name__=='__main__':run()
