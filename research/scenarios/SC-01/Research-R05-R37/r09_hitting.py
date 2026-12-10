import json,time,itertools,random
from pathlib import Path
from ortools.sat.python import cp_model
from r08_mus import cp,brute,cases
P=Path(__file__).parent
def combine(count,seed):
 rng=random.Random(seed);rules=[];p=[];blocks=[];cost=[];protected=set()
 # All blocks are independent; each has its own resources. Independent local exhaustive oracle.
 for j in range(count):
  c=cases[j%len(cases)];offset=len(p);first=len(rules);p+=c['p'];local=[]
  for name,typ,args in c['rules']:
   if typ in ('release','due'):a,t=args;args=(a+offset,t)
   elif typ in ('precedence','machine'):a,b=args;args=(a+offset,b+offset)
   else:t,cap,items=args;args=(t,cap,[(a+offset,q) for a,q in items])
   rules.append((f'B{j}_{name}',typ,args));cost.append(rng.randint(1,9))
   if typ in ('machine','precedence'):protected.add(len(rules)-1)
  blocks.append((first,len(rules),c))
 # H=10 global; each block retains its own operation domain only where needed; use H=10 for local oracle too.
 return dict(id=f'blocks-{count}',p=p,H=10,rules=rules),cost,protected,blocks
def solve(c,cost,protected):
 n=len(cost);full=(1<<n)-1;master=cp_model.CpModel();x=[master.new_bool_var(f'r{i}') for i in range(n)]
 for i in protected:master.add(x[i]==0)
 master.minimize(sum(a*b for a,b in zip(cost,x)))
 solver=cp_model.CpSolver();solver.parameters.num_search_workers=1;solver.parameters.max_time_in_seconds=5
 cores=[];iterations=0
 while iterations<1000:
  iterations+=1;status=solver.solve(master)
  if status==cp_model.INFEASIBLE:return dict(status='protected_infeasible',iterations=iterations,cores=cores)
  assert status==cp_model.OPTIMAL
  rem=sum(1<<i for i in range(n) if solver.value(x[i]));good,core=cp(c,full^rem)
  if good:return dict(status='optimal_repair',iterations=iterations,cores=cores,removed=[i for i in range(n) if rem>>i&1],cost=sum(cost[i] for i in range(n) if rem>>i&1))
  assert core and not(core&rem)
  indices=[i for i in range(n) if core>>i&1];cores.append(indices)
  master.add(sum(x[i] for i in indices)>=1)
 raise AssertionError('iteration limit')
def independent(count,seed,strict):
 c,cost,protected,blocks=combine(count,seed)
 # A protected directed cycle is deliberately unrecoverable. In recoverable tests, one precedence per cycle can be changed.
 if not strict:
  for j,(a,b,local) in enumerate(blocks):
   if local['id']=='multiple_independent_conflicts':protected.discard(a+1)
 expected=0;checks=0
 for a,b,local in blocks:
  local=dict(local,H=10);n=b-a;allowed=[i for i in range(n) if a+i not in protected];best=None
  for mask in range(1<<len(allowed)):
   rem=sum(1<<allowed[i] for i in range(len(allowed)) if mask>>i&1);checks+=1
   if brute(local,((1<<n)-1)^rem):
    z=sum(cost[a+i] for i in range(n) if rem>>i&1);best=z if best is None else min(best,z)
  if best is None:expected=None;break
  expected+=best
 t=time.perf_counter();res=solve(c,cost,protected);ms=(time.perf_counter()-t)*1000
 assert (res['status']=='protected_infeasible' if expected is None else res['status']=='optimal_repair' and res['cost']==expected),(res,expected)
 row=dict(blocks=count,rules=len(cost),operations=len(c['p']),protected=len(protected),independent_cost=expected,independent_subsets=checks,elapsed_ms=round(ms,2),**res)
 if expected is not None:
  removed=res['removed'];assert not set(removed)&protected
  full=(1<<len(cost))-1;mask=full^sum(1<<i for i in removed);assert cp(c,mask)[0]
  # positive repair costs => restoring any single removed constraint must reintroduce infeasibility.
  assert all(not cp(c,mask|(1<<i))[0] for i in removed)
 print(json.dumps({k:v for k,v in row.items() if k not in ('cores','removed')}),flush=True)
 row['constraint_names']=[r[0] for r in c['rules']];row['costs']=cost;row['protected_ids']=sorted(protected);return row
if __name__=='__main__':
 rows=[]
 for count,seed,strict in [(4,101,False),(12,103,False),(32,109,False),(4,111,True)]:
  rows.append(independent(count,seed,strict));(P/'r09-hitting-results.json').write_text(json.dumps(rows,indent=2))
