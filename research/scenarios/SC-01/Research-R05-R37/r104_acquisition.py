import json,time,itertools,random,resource
from pathlib import Path
from ortools.sat.python import cp_model
P=Path(__file__).parent
# A candidate constraint is a forbidden partial assignment (scope, pattern).
def violates(c,x):
 s,p=c;return all(x[i]==v for i,v in zip(s,p))
def acquire(n,bias,target,limit=2000):
 # Teacher only answers whether a fully specified target constraint is violated.
 # No access to target beyond the simulated membership oracle.
 remain=set(bias);learned=set();m=cp_model.CpModel();x=[m.new_bool_var('') for i in range(n)]
 solver=cp_model.CpSolver();solver.parameters.num_search_workers=1;solver.parameters.max_time_in_seconds=2
 calls=0;full=partial=0
 def teacher(p):
  nonlocal partial
  partial+=1
  return not any(all(i in p and p[i]==v for i,v in zip(s,a)) for s,a in target)
 t=time.perf_counter()
 while remain and calls<limit:
  c=min(remain);s,a=c
  m.add_assumptions([x[i] if v else x[i].Not() for i,v in zip(s,a)])
  status=solver.solve(m);calls+=1;m.clear_assumptions()
  if status==cp_model.INFEASIBLE:remain.remove(c);continue
  if status not in (cp_model.OPTIMAL,cp_model.FEASIBLE):return dict(status='unknown_solver',learned=learned,calls=calls,full=full,partial=partial)
  v=[solver.value(y) for y in x];full+=1;p=dict(enumerate(v))
  if teacher(p):
   remain={c for c in remain if not violates(c,v)}
  else:
   # A minimal negative partial assignment must match a target nogood.
   for i in list(p):
    old=p.pop(i)
    if teacher(p):p[i]=old
   s=tuple(sorted(p));a=tuple(p[i] for i in s);c=(s,a)
   if c not in bias:return dict(status='out_of_bias',learned=learned,calls=calls,full=full,partial=partial)
   assert c not in learned
   learned.add(c);remain.discard(c)
   m.add_bool_or([x[i].Not() if v else x[i] for i,v in zip(s,a)])
 return dict(status='equivalent' if not remain else 'unknown_budget',learned=learned,calls=calls,full=full,partial=partial,elapsed_ms=round((time.perf_counter()-t)*1000,2))
def independent(n,learned,target):
 if n<=12:
  for x in itertools.product((0,1),repeat=n):
   assert any(violates(c,x) for c in learned)==any(violates(c,x) for c in target)
  return 1<<n
 # Separate SAT model verifies target implies learned and reverse, via negated individual constraints.
 def check(a,b):
  m=cp_model.CpModel();x=[m.new_bool_var('') for _ in range(n)]
  for s,p in a:m.add_bool_or([x[i].Not() if v else x[i] for i,v in zip(s,p)])
  solver=cp_model.CpSolver();solver.parameters.num_search_workers=1;solver.parameters.max_time_in_seconds=2
  for s,p in b:
   m.add_assumptions([x[i] if v else x[i].Not() for i,v in zip(s,p)]);assert solver.solve(m)==cp_model.INFEASIBLE;m.clear_assumptions()
  return len(b)
 return check(learned,target)+check(target,learned)
def make(n,count,seed):
 rng=random.Random(seed);scopes=set()
 for i in range(n-2):scopes.add((i,i+1,i+2));scopes.add((i,i+2))
 while len(scopes)<count:scopes.add(tuple(sorted(rng.sample(range(n),rng.choice([2,3,4])))))
 bias={(s,a) for s in scopes for a in itertools.product((0,1),repeat=len(s))};hidden=[rng.randrange(2) for _ in range(n)]
 target=set(rng.sample(sorted(c for c in bias if not violates(c,hidden)),max(2,len(scopes)//4)))
 return bias,target
def run():
 rows=[]
 for n,count,seeds in [(6,8,range(12)),(10,16,range(12)),(12,25,range(8)),(32,90,range(3)),(64,180,range(2))]:
  for seed in seeds:
   b,t=make(n,count,991+seed);r=acquire(n,b,t);assert r['status']=='equivalent';learn=r.pop('learned');assert learn<=t
   checks=independent(n,learn,t)
   row=dict(n=n,bias=len(b),target=len(t),learned=len(learn),independent_checks=checks,**r);rows.append(row)
  group=[r for r in rows if r['n']==n];print(json.dumps(dict(n=n,cases=len(group),bias_max=max(r['bias'] for r in group),target_max=max(r['target'] for r in group),full=sum(r['full'] for r in group),partial=sum(r['partial'] for r in group),calls=sum(r['calls'] for r in group),independent_checks=sum(r['independent_checks'] for r in group),elapsed_ms=sum(r['elapsed_ms'] for r in group))),flush=True)
 # Explicit unknown if the query budget is exhausted; out-of-bias witnessed negative.
 b={((0,1),(0,0))};t={((0,),(0,))};r=acquire(2,b,t);assert r['status']=='out_of_bias'
 assert acquire(2,b,t,0)['status']=='unknown_budget'
 # An out-of-bias constraint can also be invisible to all selected queries; never claim unrestricted learning.
 out=dict(rows=rows,cases=len(rows),independent_checks=sum(r['independent_checks'] for r in rows),out_of_bias_detected=True,budget_guard=True)
 (P/'r104-acquisition-results.json').write_text(json.dumps(out,indent=2))
if __name__=='__main__':run()
