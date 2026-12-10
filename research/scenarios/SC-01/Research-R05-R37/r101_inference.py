import numpy as np,itertools,json,time,collections
from pathlib import Path
from ortools.sat.python import cp_model
P=Path(__file__).parent
# Each operation chooses one tuple (operation, machine, material kit, supplier contract).
# Explicit scenario rule: each of the other role IDs has capacity exactly one in the assignment batch.
def worlds(n,allowed):
 a=set(allowed);universe=set();common=None;count=0;perms=list(itertools.permutations(range(n)))
 for x,y,z in itertools.product(perms,repeat=3):
  w={(i,x[i],y[i],z[i]) for i in range(n)}
  if w<=a:
   count+=1;universe|=w;common=w if common is None else common&w
 return count,universe,common or set()
def classify(n,allowed):
 model=cp_model.CpModel();x=[model.new_bool_var(f't{i}') for i in range(len(allowed))]
 for role in range(4):
  for val in range(n):model.add(sum(x[i] for i,t in enumerate(allowed) if t[role]==val)==1)
 solver=cp_model.CpSolver();solver.parameters.num_search_workers=1;solver.parameters.max_time_in_seconds=1
 def ask():
  s=solver.solve(model);assert s in (cp_model.OPTIMAL,cp_model.INFEASIBLE);return s==cp_model.OPTIMAL
 if not ask():return None,None,1
 first={i for i,a in enumerate(x) if solver.value(a)};possible=set();certain=set();calls=1
 for i,a in enumerate(x):
  # A witness world establishes possibility, negated assumption tests necessity.
  if i in first:
   possible.add(allowed[i]);model.add_assumption(a.Not());yes=ask();calls+=1;model.clear_assumptions()
   if not yes:certain.add(allowed[i])
  else:
   model.add_assumption(a);yes=ask();calls+=1;model.clear_assumptions()
   if yes:possible.add(allowed[i])
 return possible,certain,calls
def parity():
 even={x for x in itertools.product((0,1),repeat=3) if sum(x)%2==0}
 odd={x for x in itertools.product((0,1),repeat=3) if sum(x)%2==1}
 for i,j in itertools.combinations(range(3),2):
  assert {(x[i],x[j]) for x in even}=={(x[i],x[j]) for x in odd}
 assert not even&odd
 return dict(pairwise_projections=3,world_a=sorted(even),world_b=sorted(odd),certain_full_tuples=0)
def run():
 rng=np.random.default_rng(871);rows=[];st=time.perf_counter()
 for n,count in [(3,60),(4,30)]:
  for i in range(count):
   # Generate observations as three independent relation-pair tables;
   # add one extra compatibility relation across non-anchor roles.
   perms=[rng.permutation(n) for _ in range(3)];planted=[tuple([j]+[int(p[j]) for p in perms]) for j in range(n)]
   prob=[.08,.25,.55,.85][i%4];pair_tables={}
   for a,b in [(0,1),(0,2),(0,3),(1,2),(2,3)]:
    table={(j,k) for j,k in itertools.product(range(n),repeat=2) if rng.random()<prob}
    table|={(t[a],t[b]) for t in planted}
    pair_tables[a,b]=table
   # Every 10th case deletes all anchor/role links for one anchor to create inconsistent observations.
   if i%10==9:pair_tables[0,1]={t for t in pair_tables[0,1] if t[0]!=0}
   allowed=[t for t in itertools.product(range(n),repeat=4) if all((t[a],t[b]) in s for (a,b),s in pair_tables.items())]
   countw,poss,cert=worlds(n,allowed);p,c,calls=classify(n,allowed)
   if countw==0:assert p is None and c is None
   else:assert p==poss and c==cert
   rows.append(dict(n=n,index=i,candidates=len(allowed),worlds=countw,possible=len(poss),certain=len(cert),impossible=len(allowed)-len(poss),calls=calls))
 out=dict(cases=len(rows),consistent=sum(x['worlds']>0 for x in rows),inconsistent=sum(x['worlds']==0 for x in rows),unique=sum(x['worlds']==1 for x in rows),ambiguous=sum(x['worlds']>1 for x in rows),candidates=sum(x['candidates'] for x in rows if x['worlds']),possible=sum(x['possible'] for x in rows),certain=sum(x['certain'] for x in rows),impossible=sum(x['impossible'] for x in rows if x['worlds']),solver_calls=sum(x['calls'] for x in rows),classification_mismatches=0,elapsed_ms=round((time.perf_counter()-st)*1000,2),parity=parity(),rows=rows)
 (P/'r101-inference-results.json').write_text(json.dumps(out,indent=2));print(json.dumps({k:v for k,v in out.items() if k!='rows'}),flush=True)
if __name__=='__main__':run()
