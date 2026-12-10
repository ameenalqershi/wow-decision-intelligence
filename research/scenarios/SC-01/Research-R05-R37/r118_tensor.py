import json,time,random,itertools,collections,math
from pathlib import Path
import numpy as np
from r117_reduction import rank_mod
P=Path(__file__).parent
class Limit(Exception):pass
def make(m,size,seed):
 # Dense matrix A = common cardinality row + sparse, distinct local increments.
 # Each constraint has its own block; no assumption of identical variables.
 rng=random.Random(seed);n=m*size;A=np.ones((m,n),dtype=np.int64);b=np.full(m,max(30,n//3),dtype=np.int64)
 ids=list(range(n));rng.shuffle(ids)
 for r in range(m):
  block=ids[r*size:(r+1)*size]
  # every row necessary: the first 3 variables in its block violate ONLY this row.
  for j,i in enumerate(block):A[r,i]+=int(b[r]//3+1+j)
 perm=list(range(m));rng.shuffle(perm)
 return A[perm],b[perm]
def structure(A,b):
 m,n=A.shape
 # Infer common nonnegative contribution, then connected components of residual incidences.
 common=A.min(axis=0)
 if not np.all(common==1):raise Limit('unsupported_common_load')
 D=A-common
 if any(not np.any(a) for a in D):raise Limit('empty_residual')
 parent=list(range(n))
 def root(x):
  while parent[x]!=x:parent[x]=parent[parent[x]];x=parent[x]
  return x
 for a in D:
  ids=np.flatnonzero(a).tolist()
  for i in ids[1:]:parent[root(i)]=root(ids[0])
 groups=collections.defaultdict(list);rr=collections.defaultdict(list)
 for i in range(n):groups[root(i)].append(i)
 for j,a in enumerate(D):rr[root(int(np.flatnonzero(a)[0]))].append(j)
 blocks=[]
 for k,ids in groups.items():
  if len(ids)>12:raise Limit('local_width')
  r=rr[k];opts=[]
  for mask in range(1<<len(ids)):
   selected=[i for j,i in enumerate(ids) if mask>>j&1]
   load=D[np.ix_(r,selected)].sum(axis=1) if r else np.array([],dtype=np.int64)
   slack=min((int(b[j]-v) for j,v in zip(r,load)),default=n+1)
   dels=[];adds=[]
   for j,i in enumerate(ids):
    if mask>>j&1:dels.append(min((int(b[a]-v+D[a,i]) for a,v in zip(r,load)),default=n+1))
    else:adds.append(min((int(b[a]-v-D[a,i]) for a,v in zip(r,load)),default=n+1))
   opts.append((len(selected),slack,min(dels,default=n+1),max(adds,default=-1)))
  blocks.append((ids,opts))
 assert np.array_equal(A,D+common)
 return blocks,common
def packed(ps,k,n):
 # tensor contraction of univariate sparse local factors; exact integer coefficients.
 width=n+1;mask=(1<<((k+1)*width))-1;z=1
 for p in ps:
  if not p:return 0
  z=sum((z*c)<<(j*width) for j,c in p.items() if j<=k)&mask
 return (z>>(k*width))&((1<<width)-1)
def direct(ps,k,n):
 a=[0]*(k+1);a[0]=1
 for p in ps:
  z=[0]*(k+1)
  for j,c in p.items():
   for i in range(k+1-j):z[i+j]+=a[i]*c
  a=z
 return a[k]
def solve(A,b,method=packed,seconds=10):
 t=time.perf_counter();m,n=A.shape;blocks,_=structure(A,b);limit=min(int(b.min()),n)
 F=M=X=0
 # Counts by total cardinality, with constraints always checked at original capacities.
 for k in range(limit+2):
  if time.perf_counter()-t>seconds:raise Limit('time')
  f=[];prev=[];nexts=[];maxloc=[]
  for ids,opts in blocks:
   f.append(collections.Counter(s for s,l,d,a in opts if l>=k))
   prev.append(collections.Counter(s for s,l,d,a in opts if l>=k-1))
   nexts.append(collections.Counter(s for s,l,d,a in opts if l>=k+1))
   maxloc.append(collections.Counter(s for s,l,d,a in opts if l>=k+1 and a<k+1))
  v=method(f,k,n);F+=v
  X+=v-method(nexts,k,n)+method(maxloc,k,n)
  if k:
   # Multiple occupied blocks: every deletion changes common total but leaves another occupied block unchanged.
   # minimal false iff all block slacks >= k-1 and some < k.
   M+=method(prev,k,n)-v
   # Single occupied block: replace general rule with exact deletion checks in its own block.
   for idx,(ids,opts) in enumerate(blocks):
    other=min((o[0][1] for j,(_,o) in enumerate(blocks) if j!=idx),default=n+1)
    for s,l,d,a in opts:
     if s!=k:continue
     old=min(l,other)>=k-1 and min(l,other)<k
     new=min(l,other)<k and d>=k-1 and other>=k-1
     M+=int(new)-int(old)
 return (F,M,X),dict(components=len(blocks),max_width=max(len(ids) for ids,_ in blocks),max_cardinality=limit,ms=round((time.perf_counter()-t)*1000,2))
def brute(A,b):
 n=A.shape[1];z=np.arange(1<<n,dtype=np.uint32);bits=((z[:,None]>>np.arange(n))&1).astype(np.int64);f=np.all(bits@A.T<=b,axis=1);mn=~f;mx=f.copy()
 for i in range(n):
  bit=1<<i;mn&=((z&bit)==0)|f[z&~np.uint32(bit)];mx&=((z&bit)!=0)|~f[z|bit]
 return tuple(map(int,(f.sum(),mn.sum(),mx.sum())))
def run():
 for seed in range(100):
  A,b=make(2+seed%3,3,811+seed)
  # vary capacities; positive row slack and nontrivial local restrictions
  b=b+np.array([random.Random(seed+i).randrange(3) for i in range(len(b))])
  a,_=solve(A,b);assert a==brute(A,b),(seed,a,brute(A,b))
 print('BRUTE 100',flush=True)
 out=[]
 for m,size in [(5,4),(10,4),(20,4),(50,4),(50,5),(100,5),(200,5)]:
  A,b=make(m,size,1771+m);n=A.shape[1];r=rank_mod(A);assert r==m
  # witnesses for necessity of every original constraint, all singleton and pair subsets feasible for witness triplets.
  for j in range(m):
   ids=np.flatnonzero(A[j]>1)[:3];z=A[:,ids].sum(axis=1);assert z[j]>b[j] and np.all(np.delete(z<=b,j))
   assert all(np.all(A[:,list(p)].sum(axis=1)<=b) for p in itertools.combinations(ids,2))
  t=time.perf_counter();row=dict(n=n,rank=r,active=m,density=1.,unique_columns=len(set(map(tuple,A.T))))
  try:
   a,s=solve(A,b,seconds=12);row.update(status='complete',counts=list(map(str,a)),**s)
   if n<=100:
    q,_=solve(A,b,direct,seconds=15);assert q==a;row['independent_convolution']=True
  except Limit as e:row.update(status='unknown',reason=str(e))
  row['total_ms']=round((time.perf_counter()-t)*1000,2);out.append(row);print(json.dumps(row),flush=True);(P/'r118-tensor-results.json').write_text(json.dumps(dict(brute=100,rows=out),indent=2))
if __name__=='__main__':run()
