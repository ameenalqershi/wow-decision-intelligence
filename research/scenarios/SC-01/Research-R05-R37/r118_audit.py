import json,time,random,collections,itertools,math
from pathlib import Path
import numpy as np
from r118_tensor import make,solve
from r117_reduction import rank_mod
from r113_weighted import cert,check,cp
P=Path(__file__).parent
def modular(p):
 def conv(ps,k,n):
  a=np.zeros(k+1,dtype=np.int64);a[0]=1
  for poly in ps:
   b=np.zeros_like(a)
   for j,c in poly.items():
    if j<=k:b[j:]+=a[:k+1-j]*c
   a=b%p
  return int(a[k])
 return conv
def run():
 data=json.load(open(P/'r118-tensor-results.json'))['rows'];out=[]
 for m,size in [(50,5),(100,5),(200,5)]:
  A,b=make(m,size,1771+m);n=A.shape[1];ref=tuple(map(int,next(r['counts'] for r in data if r['n']==n)));t=time.perf_counter()
  for p in (1000000007,1000000009):
   v,_=solve(A,b,method=modular(p),seconds=30);assert tuple(x%p for x in v)==tuple(x%p for x in ref)
  row=dict(n=n,rank=m,residue_checks=6,ms=round((time.perf_counter()-t)*1000,2));out.append(row);print('MOD',row,flush=True);(P/'r118-audit-results.json').write_text(json.dumps(out,indent=2))
 # Fully dense random coefficients and high rank; exact evidence for selected group queries, not full boundary.
 A=np.random.default_rng(123).integers(1,20,size=(50,120),dtype=np.int64);b=A.sum(axis=1)//3
 rows=[[{}, {('quota',j):int(A[j,i]) for j in range(len(b))}] for i in range(A.shape[1])];c=(rows,{('quota',j):int(v) for j,v in enumerate(b)},[])
 rng=random.Random(883);stats=collections.Counter();ranks=collections.Counter();witnesses=[]
 for k in (3,10,25,35,40,50,70,100):
  for z in range(10):
   ids=rng.sample(range(len(rows)),k);d=[{1} if i in ids else {0,1} for i in range(len(rows))]
   # Monotone model: selected set itself is the unique minimum load witness.
   x=np.zeros(len(rows),dtype=np.int64);x[ids]=1;load=A@x;bad=np.flatnonzero(load>b)
   st='impossible' if len(bad) else 'possible'
   if len(bad):
    # extract and replay exact single-resource group certificate on ALL original domains
    j=int(bad[0]);assert check(c,d,{j:1})[0]
    # reduce to subset-minimal wrt full model, then verify every single deletion
    g=ids.copy();v=load.copy()
    for i in ids:
     if np.any(v-A[:,i]>b):g.remove(i);v-=A[:,i]
    assert np.any(v>b) and all(np.all(v-A[:,i]<=b) for i in g)
    ranks[len(g)]+=1
   else:assert np.all(load<=b)
   if z<2:assert cp(c,d,1)==st;stats['cp_checks']+=1
   stats[st]+=1
 row=dict(n=120,rank=rank_mod(A),density=1.,queries=80,results=dict(stats),minimal_conflict_ranks=dict(ranks),all_family_count='unknown')
 (P/'r118-random-results.json').write_text(json.dumps(row,indent=2));print('RANDOM',row,flush=True)
if __name__=='__main__':run()
