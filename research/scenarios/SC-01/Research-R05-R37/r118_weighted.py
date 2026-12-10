import json,random,time,collections,itertools
from pathlib import Path
import numpy as np
from r118_tensor import make,brute,Limit
from r117_reduction import rank_mod
P=Path(__file__).parent
def make_weighted(m,size,seed):
 A,b=make(m,size,seed);r=random.Random(seed+1);w=np.array([r.randrange(1,4) for _ in range(A.shape[1])]);A=A-1+w
 return A,b+3,w
def discover(A,b):
 m,n=A.shape;w=A.min(axis=0);D=A-w
 if not np.all(w>0):raise Limit('common_load')
 own=[set(np.flatnonzero(a)) for a in D];components=[];seen=set()
 for j,a in enumerate(own):
  if j in seen:continue
  rs={j};ids=set(a);seen.add(j)
  while True:
   more={i for i,z in enumerate(own) if i not in seen and ids&z}
   if not more:break
   rs|=more;seen|=more
   for i in more:ids|=own[i]
  components.append((sorted(ids),sorted(rs)))
 free=set(range(n))-set.union(set(),*(a for a in own))
 components.extend(([i],[]) for i in free)
 if max(len(ids) for ids,rs in components)>10:raise Limit('residual_width')
 blocks=[]
 for ids,rs in components:
  opts=[]
  for mask in range(1<<len(ids)):
   selected=[i for j,i in enumerate(ids) if mask>>j&1]
   loads=D[np.ix_(rs,selected)].sum(axis=1) if rs else []
   slack=min((int(b[j]-v) for j,v in zip(rs,loads)),default=10**9)
   dels=[];adds=[]
   for j,i in enumerate(ids):
    if mask>>j&1:dels.append((int(w[i]),min((int(b[a]-v+D[a,i]) for a,v in zip(rs,loads)),default=10**9)))
    else:adds.append((int(w[i]),min((int(b[a]-v-D[a,i]) for a,v in zip(rs,loads)),default=10**9)))
   opts.append((sum(int(w[i]) for i in selected),slack,dels,adds))
  blocks.append(opts)
 return w,blocks
def solve(A,b,budget=6,statecap=300000):
 t=time.perf_counter();w,blocks=discover(A,b);n=len(w);W=int(w.max());U=min(int(w.sum()),int(b.min()));F=M=X=0;peak=0
 # For fixed total T, clip slack to [T-W-1,T+W] (only these comparisons matter).
 # State F: (load, min slack, min weight of locally admissible addition).
 # State M: (load, min slack, max deletion threshold); cross-block compatibility exact.
 for T in range(U+W+1):
  if time.perf_counter()-t>budget:raise Limit('time')
  hi=T+W;lo=T-W-1;INF=hi+1
  f={(0,INF,W+1):1};g={(0,INF,lo):1}
  for opts in blocks:
   ff=collections.Counter();gg=collections.Counter()
   for z,s,ds,ads in opts:
    if z>T:continue
    if s>=T:
     a=min((k for k,ss in ads if ss>=T+k),default=W+1)
     ff[z,min(s,hi),a]+=1
    if all(ss>=T-k for k,ss in ds):
     r=max((T-k for k,ss in ds),default=lo)
     gg[z,max(lo,min(s,hi)),r]+=1
   nf=collections.defaultdict(int);ng=collections.defaultdict(int)
   for (z,s,a),v in f.items():
    for (zz,ss,aa),c in ff.items():
     if z+zz<=T:nf[z+zz,min(s,ss),min(a,aa)]+=v*c
   for (z,s,r),v in g.items():
    for (zz,ss,rr),c in gg.items():
     if z+zz<=T and s>=rr and ss>=r:ng[z+zz,min(s,ss),max(r,rr)]+=v*c
   f,g=nf,ng;peak=max(peak,len(f)+len(g))
   if peak>statecap:raise Limit('states')
  F+=sum(v for (z,s,a),v in f.items() if z==T)
  X+=sum(v for (z,s,a),v in f.items() if z==T and s<T+a)
  M+=sum(v for (z,s,r),v in g.items() if z==T and s<T)
 return (F,M,X),dict(peak_states=peak,components=len(blocks),ms=round((time.perf_counter()-t)*1000,2))
def run():
 for seed in range(120):
  A,b,w=make_weighted(2+seed%3,3,771+seed);b=b+np.array([random.Random(seed+j).randrange(-3,4) for j in range(len(b))]);z,_=solve(A,b);assert z==brute(A,b),(seed,z,brute(A,b))
 print('BRUTE 120',flush=True)
 out=[]
 for m,size in [(5,4),(10,4),(20,4),(50,4),(50,5),(100,5)]:
  A,b,w=make_weighted(m,size,941+m);n=A.shape[1];assert rank_mod(A)==m
  # verify every row necessary with a triple and every proper subset feasible
  for j in range(m):
   ids=np.flatnonzero(A[j]>w)[:3];z=A[:,ids].sum(axis=1);assert z[j]>b[j] and np.all(np.delete(z<=b,j))
   assert all(np.all(A[:,list(p)].sum(axis=1)<=b) for p in itertools.combinations(ids,2))
  t=time.perf_counter();row=dict(n=n,rank=m,active=m,unique=len(set(map(tuple,A.T))),density=1.0)
  try:
   z,s=solve(A,b,budget=6);row.update(status='complete',counts=list(map(str,z)),**s)
   if n<=20:assert z==brute(A,b);row['independent_brute']=True
  except Limit as e:row.update(status='unknown',reason=str(e))
  row['total_ms']=round((time.perf_counter()-t)*1000,2);out.append(row);print(json.dumps(row),flush=True);(P/'r118-weighted-results.json').write_text(json.dumps(dict(brute=120,rows=out),indent=2))
 # adversarial truly dense residual random matrix, no separable structure
 A=np.random.default_rng(123).integers(1,20,size=(50,120),dtype=np.int64);b=A.sum(axis=1)//3
 assert rank_mod(A)==50
 try:discover(A,b);raise AssertionError('unexpected separation')
 except Limit as e:print('ADVERSARIAL',str(e),flush=True);(P/'r118-adversarial.json').write_text(json.dumps(dict(n=120,rank=50,density=1.0,status='unknown',reason=str(e))))
if __name__=='__main__':run()
