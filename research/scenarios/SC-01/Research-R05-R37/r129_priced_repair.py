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
 # Use phase-I pricing to obtain a sparse feasible LP solution, avoiding full master timeout.
 S=pywraplp.Solver.CreateSolver('GLOP');eq=[S.Constraint(1,1) for _ in groups];ub=[S.Constraint(-S.infinity(),int(b)) for b in B];x={};r=random.Random(seed);obj=S.Objective();obj.SetMinimization();scale=1/np.maximum(1.,np.minimum(B,30.))
 for k,ct in enumerate(ub):
  v=S.NumVar(0,S.infinity(),'');ct.SetCoefficient(v,-1);obj.SetCoefficient(v,float(scale[k]))
 def add(j):
  if j in x:return
  v=S.NumVar(0,S.infinity(),'');x[j]=v;eq[owners[j]].SetCoefficient(v,1)
  for k,a in cols[j][1].items():ub[k].SetCoefficient(v,a)
 for js in groups:
  add(min(js,key=lambda j:sum(a*scale[k] for k,a in cols[j][1].items())));add(r.choice(js))
 for step in range(12):
  S.SetTimeLimit(2500);st=S.Solve()
  if st!=S.OPTIMAL:return None,dict(status='unknown_lp',ms=round((time.perf_counter()-t)*1000,2))
  if obj.Value()<=1e-8:break
  price=np.maximum(0,-np.array([ct.dual_value() for ct in ub]));dual=np.array([ct.dual_value() for ct in eq]);cost=np.array([sum(price[k]*a for k,a in z.items()) for p,z in cols]);added=0
  for g,js in enumerate(groups):
   for j in sorted((j for j in js if j not in x and cost[j]-dual[g]<-1e-8),key=lambda j:cost[j])[:4]:add(j);added+=1
  if not added:return None,dict(status='unknown_pricing')
 else:return None,dict(status='unknown_rounds')
 prob=np.zeros(len(cols))
 for j,v in x.items():prob[j]=max(0,v.solution_value())
 hint=[max(js,key=lambda j:prob[j]) for js in groups];frac={g for g,j in enumerate(hint) if prob[j]<1-1e-7}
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
  s=cp_model.CpSolver();s.parameters.num_search_workers=1;s.parameters.max_time_in_seconds=max(.1,min(2.5,seconds-(time.perf_counter()-t)));st=s.solve(M)
  attempts.append(dict(status=s.status_name(st),jobs=len(selected),vars=len(v)))
  if st in (cp_model.OPTIMAL,cp_model.FEASIBLE):
   for g in selected:hint[g]=next(j for j in groups[g] if s.value(v[j]))
   p=[v for j in hint for v in cols[j][0]];assert verify(c,p);return p,dict(status='possible',fractional=initial,initial_overload=len(bad),attempts=attempts,ms=round((time.perf_counter()-t)*1000,2))
 return None,dict(status='unknown',fractional=initial,initial_overload=len(bad),attempts=attempts,ms=round((time.perf_counter()-t)*1000,2))
def run():
 out=[]
 for n,seed in [(1000,2911),(1000,18881)]:
  c,data,_=make(n,seed);p,s=solve(c,dom(c),14,998)
  if p is not None:assert physical(data,p) and verify(c,p)
  row=dict(n=n,seed=seed,model=fingerprint(c),witness=p,**s);out.append(row);print({k:v for k,v in row.items() if k!='witness'},flush=True);(P/'r129-priced-repair-results.json').write_text(json.dumps(out,separators=(',',':')))
if __name__=='__main__':run()
