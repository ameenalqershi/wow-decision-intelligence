import json,time,math
from pathlib import Path
import numpy as np
from ortools.sat.python import cp_model
from multi_erp_stress import gen,verify,solve as old_solve
from lag_dispatch import solve as bypass
from lag_bucket import solve as lag_solve,setup,evaluate,S
from multi_erp_bounds import earliest_completions
from prefix_bounds import bound as prefix_bound
P=Path(__file__).parent
def exact(c):
 m=cp_model.CpModel();n=c['n'];H=c['H'];sv=[];end=[];late=[];intervals=[[] for _ in range(c['m'])]
 for i in range(n):
  p=int(c['p'][i]);a=int(c['machine'][i]);o=int(c['offsets'][a]);shift=int(c['shift'][a]);r=int(c['release'][i]);allowed=[]
  for t in range(o,H+1,24):
   l=max(r,t);u=min(H-p,t+shift-p)
   if l<=u:allowed.append([l,u])
  x=m.new_int_var_from_domain(cp_model.Domain.from_intervals(allowed),f's{i}');sv.append(x);end.append(x+p)
  intervals[a].append(m.new_fixed_size_interval_var(x,p,f'i{i}'))
  l=m.new_int_var(0,H,f'T{i}');m.add_max_equality(l,[0,x+p-int(c['due'][i])]);late.append(l)
  if i%4:m.add(x>=end[i-1])
 for a in intervals:
  if a:m.add_no_overlap(a)
 for b in range(c['k']):
  items=[(i,int(c['q1'][i])) for i in range(n) if c['mat1'][i]==b]+[(i,int(c['q2'][i])) for i in range(n) if c['mat2'][i]==b]
  for j,t in enumerate(c['receipt_ticks'][1:]):
   expr=[]
   for i,q in items:
    v=m.new_bool_var('');m.add(sv[i]<int(t)).only_enforce_if(v);m.add(sv[i]>=int(t)).only_enforce_if(v.Not());expr.append(q*v)
   m.add(sum(expr)<=int(c['supply'][b,j]))
 m.minimize(sum(int(w)*x for w,x in zip(c['w'],late)));solver=cp_model.CpSolver();solver.parameters.num_search_workers=1;solver.parameters.max_time_in_seconds=5;solver.parameters.random_seed=1
 r=solver.solve(m);assert r==cp_model.OPTIMAL,(n,solver.status_name(r));s=np.array([solver.value(x) for x in sv],dtype=np.int64);z=verify(c,s)[0];assert z==round(solver.objective_value)
 return z
small=[];checks=0
for n in (4,8,12):
 for seed in (31,47,83):
  c=gen(n,2,4,1,'shortage',seed);z=exact(c);s,ub,_=old_solve(c,'EDD');assert verify(c,s)[0]==ub;C=int((s+c['p']).max())
  pr=prefix_bound(c)[0];assert pr<=z
  data=setup(c,C);e=earliest_completions(c);rng=np.random.default_rng(seed)
  for j in range(30):
   lam=rng.integers(0,512,size=data[3].shape,dtype=np.int64);mu=rng.integers(0,512,size=data[4].shape,dtype=np.int64);num,*_=evaluate(c,data,lam,mu,e,False);assert max(0,-(-num//S))<=z;checks+=1
  res,_=lag_solve(c,ub,C,16);assert res['lb']<=z
  small.append(dict(n=n,seed=seed,optimum=z,upper=ub,prefix_lb=pr,lag_lb=res['lb']));print('SMALL',small[-1],flush=True)
(P/'lag-small-crosscheck.json').write_text(json.dumps(dict(cases=small,random_price_checks=checks),indent=2))
hold=[]
for n,m,k,plants in ((5000,10,50,1),(100000,500,5000,10)):
 for profile,seed in (('shortage',29),('make-to-order',43)):
  c=gen(n,m,k,plants,profile,seed);t=time.perf_counter();s,z,_=old_solve(c,'EDD');assert verify(c,s)[0]==z;bm=(time.perf_counter()-t)*1000
  for weighted in (False,True):
   t=time.perf_counter();s,y,rq,bp=bypass(c,4,weighted);ms=(time.perf_counter()-t)*1000;assert verify(c,s)[0]==y
   row=dict(n=n,seed=seed,profile=profile,mode='weighted-bypass' if weighted else 'EDD-bypass',edd=z,objective=y,improvement_pct=round(100*(z-y)/max(1,z),3),baseline_ms=round(bm,2),solve_ms=round(ms,2));hold.append(row);print('HELDOUT',row,flush=True)
   (P/'lag-heldout-results.json').write_text(json.dumps(hold,indent=2))
