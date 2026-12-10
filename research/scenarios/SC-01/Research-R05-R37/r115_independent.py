import numpy as np,json,time
from pathlib import Path
from r112_bdd import make
from r115_mitm import count
from r115_coupled import make as coupled,solve,summary
P=Path(__file__).parent
def direct(w,b):
 # Exact dense integer DP with one update per original operation, no split.
 a=np.zeros(tuple(x+1 for x in b),dtype=np.int64);a[(0,)*len(b)]=1
 for row in w:
  if any(x>c for x,c in zip(row,b)):continue
  src=tuple(slice(0,c+1-x) for x,c in zip(row,b));dst=tuple(slice(x,c+1) for x,c in zip(row,b))
  a[dst]+=a[src].copy()
 return int(a.sum(dtype=np.int64))
def modprod(polys,limit,p):
 a=np.zeros(limit+1,dtype=np.int64);a[0]=1
 for poly in polys:
  b=np.zeros_like(a)
  for j,c in poly.items():
   if j<=limit:b[j:]=(b[j:]+a[:limit+1-j]*c)%p
  a=b
 return a
def audit_mod(n,r,p):
 B,W,blocks,local_min,_=summary(n,r)
 f=int(modprod([x[0] for x in blocks],B,p).sum()%p)
 m=(local_min+sum(int(modprod([x[1][e] for x in blocks],B+e,p)[B+e]) for e in range(1,W+1)))%p
 x=sum(int(modprod([z[2][e] for z in blocks],B-e,p)[B-e]) for e in range(min(B,W-1)+1))
 if B>=W:x+=int(modprod([z[2][W] for z in blocks],B-W,p).sum()%p)
 return f,m,x%p
def run():
 a=[]
 for n in (32,36,40):
  for profile in ('weighted','sparse'):
   w,b=make(n,3,441+n,profile);v,_=count(w,b);t=time.perf_counter();u=direct(w,b);assert u==v
   row=dict(n=n,profile=profile,count=str(v),direct_ms=round((time.perf_counter()-t)*1000,2),exact_match=True);a.append(row);print('DIRECT',row,flush=True)
 z=[]
 for n in (400,800,1600):
  r=coupled(n,1731+n);v,_=solve(n,r);t=time.perf_counter()
  for p in (1000000007,1000000009):assert audit_mod(n,r,p)==tuple(x%p for x in v)
  row=dict(n=n,modular_checks=6,primes=[1000000007,1000000009],ms=round((time.perf_counter()-t)*1000,2),exact_residue_match=True);z.append(row);print('MOD',row,flush=True)
 (P/'r115-independent-results.json').write_text(json.dumps(dict(direct=a,modular=z),indent=2))
if __name__=='__main__':run()
