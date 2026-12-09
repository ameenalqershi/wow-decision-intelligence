import json,random,csv,time,math,statistics,bisect,itertools
from pathlib import Path
from ortools.sat.python import cp_model
from ortools.linear_solver import pywraplp
import ortools
P=Path(__file__).parent
def job(p,d,w,q):return dict(p=p,d=d,w=w,q=q)
def make(name,level,jobs,H,initial=0,receipts=(),outage=()):return dict(id=name,level=level,jobs=jobs,horizon=H,initial=initial,receipts=list(receipts),outage=list(outage))
cases=[make('L0-anchor','L0',[job(3,4,3,0),job(2,2,1,0)],10),make('L1-anchor','L1',[job(3,4,3,1),job(2,2,1,1)],10,1,[(3,1)]),make('L1-outage-reference','L1+outage-smoke',[job(3,4,3,1),job(2,2,1,1)],10,1,[(3,1)],[(1,3)]),make('L1-stock-short','L1',[job(2,2,1,2),job(2,4,1,2)],10,1,[(3,2)]),make('L1-late-receipt','L1',[job(2,2,1,1)],5,0,[(5,1)]),make('L1-idle-benefit','L1',[job(4,20,1,1),job(1,2,10,2)],12,1,[(1,2)]),make('L1-horizon-short','L1',[job(4,4,1,1),job(4,8,1,1)],7,2),make('L1-zero-weights','L1',[job(2,0,0,1),job(1,0,0,1)],5,1,[(2,1)]),make('L1-receipt-boundary','L1',[job(2,4,1,3)],4,1,[(2,2)]),make('L1-same-tick-receipts','L1',[job(1,3,1,3)],4,0,[(2,1),(2,2)])]
for n in [4,6,8,10,12,14]:
 for seed in [17,29,43]:
  rng=random.Random(seed*100+n); js=[job(rng.randint(1,5),rng.randint(2,3*n),rng.randint(1,9),rng.randint(1,3)) for _ in range(n)]; H=sum(j['p'] for j in js)+10; q=sum(j['q'] for j in js); a=q//3; b=q//3
  cases.extend([make(f'L0-n{n}-s{seed}','L0',[dict(j,q=0) for j in js],H),make(f'L1-n{n}-s{seed}','L1',js,H,a,[(3,b),(8,q-a-b)])])
def supply(c,t):return c['initial']+sum(q for r,q in c['receipts'] if r<=t)
def verify(c,s):
 j=c['jobs']; H=c['horizon']
 assert len(s)==len(j) and all(isinstance(a,int) and 0<=a<=H-x['p'] for a,x in zip(s,j))
 for t in range(H):
  occ=sum(a<=t<a+x['p'] for a,x in zip(s,j))
  assert occ<=1 and not(occ and any(a<=t<b for a,b in c['outage']))
  assert sum(x['q'] for a,x in zip(s,j) if a<=t)<=supply(c,t)
 return sum(x['w']*max(0,a+x['p']-x['d']) for a,x in zip(s,j))
def cp(c):
 m=cp_model.CpModel(); H=c['horizon']; j=c['jobs']
 s=[m.new_int_var(0,H-x['p'],f's{i}') for i,x in enumerate(j)]
 it=[m.new_fixed_size_interval_var(a,x['p'],f'i{i}') for i,(a,x) in enumerate(zip(s,j))]
 it += [m.new_fixed_size_interval_var(a,b-a,f'down{k}') for k,(a,b) in enumerate(c['outage'])]
 m.add_no_overlap(it)
 arrivals=[(0,c['initial'])]+c['receipts']; times=[r for r,q in arrivals]+s; changes=[q for r,q in arrivals]+[-x['q'] for x in j]
 m.add_reservoir_constraint(times,changes,0,sum(q for r,q in arrivals))
 late=[m.new_int_var(0,H,f't{i}') for i in range(len(j))]
 for a,x,t in zip(s,j,late):m.add_max_equality(t,[0,a+x['p']-x['d']])
 m.minimize(sum(x['w']*t for x,t in zip(j,late)))
 solver=cp_model.CpSolver();solver.parameters.num_search_workers=1;solver.parameters.random_seed=1;solver.parameters.max_time_in_seconds=2
 t=time.perf_counter();r=solver.solve(m);ms=(time.perf_counter()-t)*1000
 status=solver.status_name(r).lower()
 if r not in (cp_model.OPTIMAL,cp_model.FEASIBLE):return status,None,None,ms,None
 ss=[int(solver.value(a)) for a in s];z=verify(c,ss);assert abs(z-solver.objective_value)<1e-6
 return status,z,solver.best_objective_bound,ms,ss
def mip(c,name):
 m=pywraplp.Solver.CreateSolver(name)
 if m is None:return 'unavailable',None,None,0,None
 m.SetNumThreads(1);m.SetTimeLimit(2000)
 H=c['horizon'];j=c['jobs']; x={(i,t):m.BoolVar(f'x{i}_{t}') for i,a in enumerate(j) for t in range(H-a['p']+1) if not any(t<b and t+a['p']>d for d,b in c['outage'])}
 for i in range(len(j)):m.Add(sum(v for (k,t),v in x.items() if k==i)==1)
 for t in range(H):
  m.Add(sum(v for (i,s),v in x.items() if s<=t<s+j[i]['p'])<=1)
  m.Add(sum(j[i]['q']*v for (i,s),v in x.items() if s<=t)<=supply(c,t))
 m.Minimize(sum(j[i]['w']*max(0,t+j[i]['p']-j[i]['d'])*v for (i,t),v in x.items()))
 t=time.perf_counter();r=m.Solve();ms=(time.perf_counter()-t)*1000
 status={m.OPTIMAL:'optimal',m.FEASIBLE:'feasible',m.INFEASIBLE:'infeasible',m.NOT_SOLVED:'not_solved',m.ABNORMAL:'abnormal',m.UNBOUNDED:'unbounded'}.get(r,str(r))
 if r not in (m.OPTIMAL,m.FEASIBLE):return status,None,None,ms,None
 ss=[-1]*len(j)
 for (i,t),v in x.items():
  if v.solution_value()>.5:ss[i]=t
 z=verify(c,ss);assert abs(z-m.Objective().Value())<1e-5
 return status,z,m.Objective().BestBound(),ms,ss
def dispatch(c):
 j=c['jobs'];n=len(j);ids=list(range(n));H=c['horizon']; available=[supply(c,t) for t in range(H+1)]
 def start(t,q,i):
  a=max(t,bisect.bisect_left(available,q+j[i]['q']))
  for l,r in sorted(c['outage']):
   if a<r and a+j[i]['p']>l:a=r
  return a
 def seq(order):
  t=q=0;s=[-1]*n
  for i in order:
   a=start(t,q,i);t=a+j[i]['p'];q+=j[i]['q'];s[i]=a
   if t>H:return None
  return verify(c,s)
 orders={'fifo':ids,'spt':sorted(ids,key=lambda i:(j[i]['p'],i)),'edd':sorted(ids,key=lambda i:(j[i]['d'],i)),'wspt':sorted(ids,key=lambda i:(j[i]['p']/j[i]['w'] if j[i]['w'] else math.inf,i))}
 rem=set(ids);order=[];t=q=0
 while rem:
  avg=statistics.mean(j[i]['p'] for i in rem);i=max(rem,key=lambda i:(j[i]['w']/j[i]['p']*math.exp(-max(0,j[i]['d']-j[i]['p']-t)/(2*avg)),-i));t=start(t,q,i)+j[i]['p'];q+=j[i]['q'];order.append(i);rem.remove(i)
 orders['atc']=order
 return {k:seq(v) for k,v in orders.items()}
print('ORTools',ortools.__version__,flush=True)
for name in ['SCIP','CBC','HIGHS']:
 m=pywraplp.Solver.CreateSolver(name);print(name,m.SolverVersion() if m else 'unavailable',flush=True)
rows=[];plans=[]
for c in cases:
 row={'case':c['id'],'level':c['level'],'n':len(c['jobs']),**dispatch(c)}
 for name,fn in [('cp_sat',cp),('scip',lambda c:mip(c,'SCIP')),('cbc',lambda c:mip(c,'CBC')),('highs',lambda c:mip(c,'HIGHS'))]:
  st,z,lb,ms,ss=fn(c);row.update({name+'_status':st,name+'_z':z,name+'_bound':lb,name+'_ms':round(ms,3)})
  if ss is not None:plans.append(dict(case=c['id'],solver=name,starts=ss,z=z))
 optimal={row[k+'_z'] for k in ['cp_sat','scip','cbc','highs'] if row[k+'_status']=='optimal'}
 assert len(optimal)<=1
 if optimal:assert all(row[k+'_status']!='infeasible' for k in ['cp_sat','scip','cbc','highs'])
 rows.append(row);print(c['id'],[(k,row[k+'_status'],row[k+'_z']) for k in ['cp_sat','scip','cbc','highs']],flush=True)
 with (P/'multi-results.csv').open('w',newline='') as f:w=csv.DictWriter(f,fieldnames=rows[0]);w.writeheader();w.writerows(rows)
 (P/'multi-plans.json').write_text(json.dumps(plans,indent=2))
(P/'cases.json').write_text(json.dumps(cases,indent=2))
