import json,time,collections
from pathlib import Path
from ortools.sat.python import cp_model
import r105_auto as A
from r105_fractional import make
P=Path(__file__).parent
def oracle(n,f):
 m=cp_model.CpModel();x=[m.new_bool_var('') for _ in range(n)];rows=[];ind=[]
 for j,(s,allowed) in enumerate(f):
  if not allowed:return None,None,0
  ls=[]
  for a in sorted(allowed):
   y=m.new_bool_var('');ls.append(y);rows.append((j,a))
   for v,b in zip(s,a):m.add(x[v]==b).only_enforce_if(y)
  m.add_exactly_one(ls);ind.extend(ls)
 # Include both values for all variables, including isolated variables.
 ind+=x+[v.Not() for v in x]
 solver=cp_model.CpSolver();solver.parameters.num_search_workers=1;solver.parameters.max_time_in_seconds=3
 unseen=set(range(len(ind)));seen=set();calls=0
 while unseen:
  q=m.new_bool_var('');m.add_bool_or([ind[i] for i in unseen]).only_enforce_if(q);m.add_assumption(q)
  st=solver.solve(m);calls+=1;m.clear_assumptions();m.add(q==0)
  if st==cp_model.INFEASIBLE:break
  assert st in (cp_model.OPTIMAL,cp_model.FEASIBLE)
  moved={i for i in unseen if solver.value(ind[i])};assert moved
  seen|=moved;unseen-=moved
 if not seen:return None,None,calls
 out=[set() for _ in f]
 for i,(j,a) in enumerate(rows):
  if i in seen:out[j].add(a)
 k=len(rows);poss=[{a for a,i in ((1,k+j),(0,k+n+j)) if i in seen} for j in range(n)]
 return poss,out,calls
def run():
 t=time.perf_counter();results=[]
 for n in (18,24,32):
  for seed in range(4):
   f=make(n,seed+871)
   p,a,c=oracle(n,f);r=A.infer(n,f,'fill',cap=100000,totalcap=500000)
   assert r['status']=='consistent' and r.pop('poss')==p and r.pop('retained')==a
   results.append(dict(n=n,seed=seed,relations=len(f),support_queries=c,candidate_tuples=sum(len(v) for s,v in f),supported_tuples=sum(map(len,a)),**r))
 # Non-compressible complete graph (pair factors, no shared incidence signatures), no proof from budget failure.
 f=[((i,j),{(0,0),(0,1),(1,0),(1,1)}) for i in range(45) for j in range(i+1,45)]
 b=A.infer(45,f,'degree');assert b['status']=='unknown' and 'poss' not in b and 'retained' not in b
 # explicit contradiction, not a budget failure
 f=[((0,1),{(0,0),(1,1)}),((1,2),{(0,0),(1,1)}),((0,2),{(0,1),(1,0)})]
 r=A.infer(3,f);p,a,c=oracle(3,f);assert r['status']=='inconsistent' and p is None
 out=dict(cases=len(results),candidate_tuples=sum(r['candidate_tuples'] for r in results),supported_tuples=sum(r['supported_tuples'] for r in results),oracle_calls=sum(r['support_queries'] for r in results),mismatches=0,dense_budget=b,contradiction_pass=True,elapsed_ms=round((time.perf_counter()-t)*1000,2),rows=results)
 (P/'r105-independent-results.json').write_text(json.dumps(out,indent=2));print(json.dumps({k:v for k,v in out.items() if k!='rows'}),flush=True)
if __name__=='__main__':run()
