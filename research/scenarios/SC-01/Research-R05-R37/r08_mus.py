import itertools,json,time
from pathlib import Path
from ortools.sat.python import cp_model
P=Path(__file__).parent
def brute(c,mask):
 p=c['p'];H=c['H'];rules=c['rules']
 for s in itertools.product(*(range(H-x+1) for x in p)):
  ok=True
  for k,(name,typ,args) in enumerate(rules):
   if not(mask>>k&1):continue
   if typ=='release':i,t=args;good=s[i]>=t
   elif typ=='due':i,t=args;good=s[i]+p[i]<=t
   elif typ=='precedence':i,j=args;good=s[i]+p[i]<=s[j]
   elif typ=='machine':i,j=args;good=s[i]+p[i]<=s[j] or s[j]+p[j]<=s[i]
   elif typ=='stock':
    t,capacity,items=args;good=sum(q for i,q in items if s[i]<t)<=capacity
   else:raise ValueError(typ)
   if not good:ok=False;break
  if ok:return True
 return False
def cp(c,mask,wantcore=False):
 m=cp_model.CpModel();p=c['p'];H=c['H'];s=[m.new_int_var(0,H-x,f's{i}') for i,x in enumerate(p)];ass={}
 for k,(name,typ,args) in enumerate(c['rules']):
  if not(mask>>k&1):continue
  a=m.new_bool_var(name);ass[a.Index()]=k;m.add_assumption(a)
  if typ=='release':i,t=args;m.add(s[i]>=t).only_enforce_if(a)
  elif typ=='due':i,t=args;m.add(s[i]+p[i]<=t).only_enforce_if(a)
  elif typ=='precedence':i,j=args;m.add(s[i]+p[i]<=s[j]).only_enforce_if(a)
  elif typ=='machine':
   i,j=args;b=m.new_bool_var('orientation');m.add(s[i]+p[i]<=s[j]).only_enforce_if([a,b]);m.add(s[j]+p[j]<=s[i]).only_enforce_if([a,b.Not()])
  elif typ=='stock':
   t,cap,items=args;terms=[]
   for i,q in items:
    b=m.new_bool_var('before');m.add(s[i]<t).only_enforce_if(b);m.add(s[i]>=t).only_enforce_if(b.Not());terms.append(q*b)
   m.add(sum(terms)<=cap).only_enforce_if(a)
 solver=cp_model.CpSolver();solver.parameters.num_search_workers=1;solver.parameters.max_time_in_seconds=2
 status=solver.solve(m)
 assert status in (cp_model.OPTIMAL,cp_model.FEASIBLE,cp_model.INFEASIBLE)
 if status==cp_model.INFEASIBLE:return False,sum(1<<ass[x] for x in solver.sufficient_assumptions_for_infeasibility())
 return True,0
def analyze(c):
 n=len(c['rules']);allmask=(1<<n)-1;truth={};calls=0
 for mask in range(1<<n):
  a=brute(c,mask);b,_=cp(c,mask);assert a==b,(c['id'],mask);truth[mask]=a;calls+=1
 mus=[x for x in truth if not truth[x] and all(truth[x^(1<<i)] for i in range(n) if x>>i&1)]
 mcs=[x for x in truth if truth[allmask^x] and all(not truth[allmask^(x^(1<<i))] for i in range(n) if x>>i&1)]
 assert not truth[allmask]
 feasible,core=cp(c,allmask);assert not feasible and not truth[core]
 # Shrink a solver core by deletion; this returns one inclusion-minimal conflict, not necessarily minimum cardinality.
 for i in range(n):
  if core>>i&1 and not cp(c,core^(1<<i))[0]:core^=1<<i
 assert core in mus
 # Hitting set duality: all repair sets intersect all minimal conflicts.
 assert all(all(a&b for a in mus) for b in mcs)
 def names(x):return [c['rules'][i][0] for i in range(n) if x>>i&1]
 return dict(id=c['id'],subsets=calls,mus=[names(x) for x in mus],mcs=[names(x) for x in mcs],shrunk_core=names(core),min_repair_cardinality=min(x.bit_count() for x in mcs))
def R(name,typ,*a):return(name,typ,a)
cases=[
dict(id='interval_overload',p=[2,2],H=8,rules=[R('release_A','release',0,3),R('release_B','release',1,3),R('deadline_A','due',0,6),R('deadline_B','due',1,6),R('exclusive_machine','machine',0,1)]),
dict(id='indirect_material',p=[2,2,2,2],H=10,rules=[R('A_before_C','precedence',0,2),R('B_before_D','precedence',1,3),R('deadline_C','due',2,5),R('deadline_D','due',3,5),R('material_before_5','stock',5,1,[(0,1),(1,1)])]),
dict(id='multiple_independent_conflicts',p=[2,2,2],H=7,rules=[R('A_before_B','precedence',0,1),R('B_before_A','precedence',1,0),R('release_C','release',2,4),R('deadline_C','due',2,5),R('irrelevant_stock','stock',3,3,[(0,1),(1,1),(2,1)])]),
dict(id='overlapping_cores',p=[2,2,2],H=7,rules=[R('deadline_A','due',0,2),R('deadline_B','due',1,2),R('deadline_C','due',2,2),R('machine_AB','machine',0,1),R('machine_AC','machine',0,2),R('machine_BC','machine',1,2),R('early_stock','stock',1,1,[(0,1),(1,1),(2,1)])])]
if __name__=='__main__':
 st=time.perf_counter();rows=[]
 for c in cases:
  r=analyze(c);rows.append(r);print(json.dumps(r),flush=True)
 (P/'r08-mus-results.json').write_text(json.dumps(dict(rows=rows,total_subsets=sum(r['subsets'] for r in rows),elapsed_ms=round((time.perf_counter()-st)*1000,2)),indent=2))
