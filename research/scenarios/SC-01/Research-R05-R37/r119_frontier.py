import numpy as np,json,random,time,collections,itertools
from pathlib import Path
from r119_bounds import make,exact
from r119_compressed import solve
from r117_reduction import rank_mod
P=Path(__file__).parent
def run():
 out=[]
 for n in (30,32,34):
  A,b=make(n,50,819+n,'mixed')
  # independent reference: export raw integer data to isolated local C++ enumerator.
  (P/f'r119-ref-{n}.txt').write_text(f'{n} {len(b)}\n'+' '.join(map(str,b))+'\n'+'\n'.join(' '.join(map(str,a)) for a in A.T)+'\n')
  print('DATA',n,__import__('hashlib').sha256((P/f'r119-ref-{n}.txt').read_bytes()).hexdigest(),flush=True)
 for n,m in [(120,50),(200,50),(500,100),(1000,200)]:
  A,b=make(n,m,123 if n==120 else 910+n,'random')
  if n==120:b=A.sum(axis=1)//3
  rng=random.Random(n);F=set();M=set();t=time.perf_counter()
  # Maximal feasible: greedy add in random order. Minimal infeasible: greedy delete from full set.
  # For a downward closed family each greedy endpoint has exact global minimality/maximality.
  for trial in range(200):
   ids=list(range(n));rng.shuffle(ids);v=np.zeros(m,dtype=np.int64);s=[]
   for i in ids:
    if np.all(v+A[:,i]<=b):s.append(i);v+=A[:,i]
   f=tuple(sorted(s));assert np.all(v<=b)
   rem=sorted(set(ids)-set(s));assert np.all(np.any(v[:,None]+A[:,rem]>b[:,None],axis=0));F.add(f)
   rng.shuffle(ids);v=A.sum(axis=1);s=set(ids)
   for i in ids:
    if np.any(v-A[:,i]>b):s.remove(i);v-=A[:,i]
   q=tuple(sorted(s));assert np.any(v>b) and np.all(v[:,None]-A[:,q]<=b[:,None]);M.add(q)
  row=dict(n=n,rows=m,rank=rank_mod(A),queries=400,minimal_unique=len(M),maximal_unique=len(F),minimal_rank_range=[min(map(len,M)),max(map(len,M))],maximal_rank_range=[min(map(len,F)),max(map(len,F))],ms=round((time.perf_counter()-t)*1000,2));out.append(row);print('FRONTIER',json.dumps(row),flush=True)
  # independent dense matrix verification of every retained boundary, and preserve evidence.
  for kind,groups in [('minimal',M),('maximal',F)]:
   for g in groups:
    x=np.zeros(n,dtype=np.int64);x[list(g)]=1;v=A@x
    if kind=='minimal':assert np.any(v>b) and np.all(A[:,x==1]>=(v-b)[:,None])
    else:assert np.all(v<=b) and np.all(np.any(A[:,x==0]>(b-v)[:,None],axis=0))
  (P/f'r119-frontier-{n}-evidence.json').write_text(json.dumps(dict(n=n,m=m,A=A.tolist(),b=b.tolist(),minimal=sorted(M),maximal=sorted(F)),separators=(',',':')))
  (P/'r119-frontier-results.json').write_text(json.dumps(out,indent=2))
if __name__=='__main__':run()
