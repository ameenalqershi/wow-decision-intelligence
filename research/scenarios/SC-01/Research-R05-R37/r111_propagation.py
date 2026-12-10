import json,random,time,itertools,collections
from pathlib import Path
from r108_diverse import verify
from r111_compressed import compress,make
from ortools.sat.python import cp_model
P=Path(__file__).parent
def bounds(s,A,B,K,lo,hi):
 # x+y<=A, y+z<=B, x+y+z>=K, group counts within conditioned intervals.
 # Exact projection: enumerate shared class count y, keep independent x/z intervals.
 mn=[None]*3;mx=[None]*3;witness=None
 for y in range(lo[1],min(hi[1],A-lo[0],B-lo[2])+1):
  X=min(hi[0],A-y);Z=min(hi[2],B-y)
  if X<lo[0] or Z<lo[2] or X+y+Z<K:continue
  l=(max(lo[0],K-y-Z),y,max(lo[2],K-y-X));h=(X,y,Z)
  if witness is None:witness=h
  for i in range(3):
   mn[i]=l[i] if mn[i] is None else min(mn[i],l[i]);mx[i]=h[i] if mx[i] is None else max(mx[i],h[i])
 return None if witness is None else (mn,mx,witness)
def oracle(s,A,B,K,lo,hi):
 m=cp_model.CpModel();x=[m.new_int_var(lo[i],hi[i],'') for i in range(3)]
 m.add(x[0]+x[1]<=A);m.add(x[1]+x[2]<=B);m.add(sum(x)>=K)
 z=cp_model.CpSolver();z.parameters.num_search_workers=1
 if z.solve(m)==cp_model.INFEASIBLE:return None
 a=[];b=[]
 for v in x:
  m.minimize(v);assert z.solve(m)==cp_model.OPTIMAL;a.append(z.value(v))
  m.maximize(v);assert z.solve(m)==cp_model.OPTIMAL;b.append(z.value(v))
 return a,b
def run():
 rng=random.Random(611);checks=0
 for _ in range(400):
  s=[rng.randrange(1,10) for _ in range(3)];lo=[rng.randrange(v+1) for v in s];hi=[rng.randrange(a,v+1) for a,v in zip(lo,s)]
  A,B,K=rng.randrange(18),rng.randrange(18),rng.randrange(24)
  a=bounds(s,A,B,K,lo,hi)
  worlds=[x for x in itertools.product(*(range(l,h+1) for l,h in zip(lo,hi))) if x[0]+x[1]<=A and x[1]+x[2]<=B and sum(x)>=K]
  assert (a is None)==(not worlds)
  if worlds:assert a[:2]==([min(x[i] for x in worlds) for i in range(3)],[max(x[i] for x in worlds) for i in range(3)])
  checks+=1
 rows=[]
 for n in (30,300,3000,10000,50000):
  sizes=[n//3,n//3,n-2*(n//3)];c=make(sizes,77);sig,s,w,b,g=compress(c[0],c[1]);idx=[next(i for i,q in enumerate(sig) if q[:2]==z) for z in [(1,0),(1,1),(0,1)]];groups=[g[sig[i]] for i in idx];s=[s[i] for i in idx];A,B=b[:2];K=A+B
  raw,cap,nog=c
  # Explicit common production target expressed as a late-window quota, with unit incidence.
  cap['late_quota']=n-K
  for row in raw:row[0]['late_quota']=1
  t=time.perf_counter();a=bounds(s,A,B,K,[0]*3,s)
  assert a[:2]==([A,0,B],[A,0,B])
  assert bounds(s,A,B,K,[0,1,0],s) is None
  assert bounds(s,A,B,K+1,[0]*3,s) is None
  p=[0]*n
  for ids,num in zip(groups,a[2]):
   for i in ids[:num]:p[i]=1
  assert verify(c,p)
  # A quota certificate: x+y+z<=A+B-y, hence y=0 under target K.
  # Each optional X/Z element is possible by symmetry in the original incidence signatures.
  assert all(raw[i][0]==raw[j][0] and raw[i][1]==raw[j][1] for ids in groups for i,j in zip(ids,ids[1:]))
  # Forcing all X feasible selections identifies compulsory others in that group via conditioning.
  for q in range(10):
   lo=[rng.randrange(A+1),0,rng.randrange(B+1)]
   hi=[rng.randrange(A,s[0]+1),s[1],rng.randrange(B,s[2]+1)]
   a2=bounds(s,A,B,K,lo,hi);assert a2[:2]==([A,0,B],[A,0,B])
   if n<=300:assert oracle(s,A,B,K,lo,hi)==a2[:2]
  row=dict(n=n,classes=3,density=1.0,machine_quota=A,worker_quota=B,throughput=K,impossible_early=s[1],feasible_early=s[0]+s[2],certain_late=s[1],ms=round((time.perf_counter()-t)*1000,2),cp_condition_checks=10 if n<=300 else 0,all_group_classification_analytic=True)
  rows.append(row);print(json.dumps(row),flush=True)
 (P/'r111-propagation-results.json').write_text(json.dumps(dict(brute_cases=checks,rows=rows),indent=2));print('BRUTE',checks)
if __name__=='__main__':run()
