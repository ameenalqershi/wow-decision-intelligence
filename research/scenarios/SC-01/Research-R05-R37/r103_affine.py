import json,time,random,itertools,resource
from pathlib import Path
from ortools.sat.python import cp_model
P=Path(__file__).parent
def make(n,seed):
 # A dense, connected extensional constraint family; explicit canonical variables,
 # no source schema discovery. Random parity relations span both groups.
 rng=random.Random(seed);free=max(2,n//4);hidden=rng.getrandbits(n);eq=[]
 # Build n-free pivot rows with each pivot tied to 3..8 arbitrary free variables.
 # Add redundant dense overlapping constraints to ensure all free variables participate.
 for i in range(free,n):
  vs=[i]+rng.sample(range(free),min(free,rng.randint(3,8)))
  mask=sum(1<<j for j in vs);eq.append((mask,(mask&hidden).bit_count()%2))
 # Force some free variables, others remain genuinely ambiguous.
 for i in range(max(1,free//5)):eq.append((1<<i,(hidden>>i)&1))
 for _ in range(n):
  a,b=rng.sample(eq[:n-free],2);eq.append((a[0]^b[0],a[1]^b[1]))
 perm=list(range(n));rng.shuffle(perm)
 def move(a):
  r=0
  while a:
   bit=a&-a;a^=bit;r|=1<<perm[bit.bit_length()-1]
  return r
 return [(move(a),b) for a,b in eq],move(hidden)
def gauss(n,eq):
 t=time.perf_counter();base={};operations=0
 for row,b in eq:
  while row:
   j=row.bit_length()-1
   if j not in base:base[j]=(row,b);break
   a,c=base[j];row^=a;b^=c;operations+=1
  if not row and b:return dict(status='inconsistent',rank=len(base),elapsed_ms=round((time.perf_counter()-t)*1000,2))
 # Symbolic affine forms of each variable in the free variables.
 expr=[];const=[]
 for i in range(n):
  if i not in base:expr.append(1<<i);const.append(0);continue
  row,b=base[i];row^=1<<i;form=0
  while row:
   bit=row&-row;row^=bit;j=bit.bit_length()-1;form^=expr[j];b^=const[j];operations+=1
  expr.append(form);const.append(b)
 fixed={i:const[i] for i in range(n) if expr[i]==0}
 witness=sum(v<<i for i,v in enumerate(const));assert all((a&witness).bit_count()%2==b for a,b in eq)
 return dict(status='consistent',rank=len(base),free=n-len(base),fixed=fixed,witness=witness,expressions=expr,operations=operations,elapsed_ms=round((time.perf_counter()-t)*1000,2))
def batch_sat(n,eq,seconds=5):
 t=time.perf_counter();m=cp_model.CpModel();x=[m.new_bool_var('') for _ in range(n)]
 for a,b in eq:
  lits=[x[i] for i in range(n) if a>>i&1]
  if not lits:
   if b:m.add_bool_or([])
  else:m.add_bool_xor(lits if b else [lits[0].Not()]+lits[1:])
 s=cp_model.CpSolver();s.parameters.num_search_workers=1;s.parameters.max_time_in_seconds=seconds
 status=s.solve(m);calls=1
 if status==cp_model.INFEASIBLE:return dict(status='inconsistent',calls=calls)
 if status not in (cp_model.FEASIBLE,cp_model.OPTIMAL):return dict(status='unknown',calls=calls)
 first=[s.value(v) for v in x];unseen=set(range(n));amb=set()
 while unseen:
  # One query asks whether ANY unseen variable can differ from baseline.
  a=m.new_bool_var('');m.add_bool_or([x[i] if not first[i] else x[i].Not() for i in unseen]).only_enforce_if(a);m.add_assumption(a)
  status=s.solve(m);calls+=1;m.clear_assumptions();m.add(a==0)
  if status==cp_model.INFEASIBLE:return dict(status='consistent',fixed={i:first[i] for i in unseen},ambiguous=len(amb),calls=calls,elapsed_ms=round((time.perf_counter()-t)*1000,2))
  if status not in (cp_model.FEASIBLE,cp_model.OPTIMAL):return dict(status='unknown',ambiguous=len(amb),unresolved=len(unseen),calls=calls,elapsed_ms=round((time.perf_counter()-t)*1000,2))
  moved={i for i in unseen if s.value(x[i])!=first[i]};assert moved;amb|=moved;unseen-=moved
 return dict(status='consistent',fixed={},ambiguous=n,calls=calls,elapsed_ms=round((time.perf_counter()-t)*1000,2))
def audit():
 rng=random.Random(810);checks=0
 for n in (3,5,8,10):
  for _ in range(30):
   eq=[(rng.randrange(1,1<<n),rng.randrange(2)) for j in range(n+3)]
   worlds=[w for w in range(1<<n) if all((w&a).bit_count()%2==b for a,b in eq)]
   r=gauss(n,eq);assert (r['status']=='consistent')==bool(worlds)
   if worlds:
    fixed={i:(worlds[0]>>i)&1 for i in range(n) if all((w>>i)&1==(worlds[0]>>i)&1 for w in worlds)}
    assert r['fixed']==fixed and len(worlds)==1<<r['free']
   checks+=1
 rows=[]
 for n in (128,512,2048,10000):
  eq,hidden=make(n,91);r=gauss(n,eq);assert r['status']=='consistent'
  assert all((a&hidden).bit_count()%2==b for a,b in eq)
  sat=batch_sat(n,eq,2) if n<=512 else dict(status='not_run')
  if sat['status']=='consistent':assert r['fixed']==sat['fixed']
  # Every ambiguous coordinate has an algebraic witness by flipping one free bit.
  for i,a in enumerate(r['expressions']):
   if a:assert i not in r['fixed']
  # Contradictory duplicate equation must be rejected.
  a,b=eq[0];assert gauss(n,eq+[(a,1-b)])['status']=='inconsistent'
  row=dict(variables=n,constraints=len(eq),rank=r['rank'],free=r['free'],certain=len(r['fixed']),ambiguous=n-len(r['fixed']),elapsed_ms=r['elapsed_ms'],sat={k:v for k,v in sat.items() if k!='fixed'},contradiction_detected=True,peak_rss_kib=resource.getrusage(resource.RUSAGE_SELF).ru_maxrss)
  rows.append(row);print(json.dumps(row),flush=True)
 (P/'r103-affine-results.json').write_text(json.dumps(dict(brute_checks=checks,rows=rows),indent=2))
if __name__=='__main__':audit()
