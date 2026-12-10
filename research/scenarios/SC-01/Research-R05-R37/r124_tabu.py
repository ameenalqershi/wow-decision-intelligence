import numpy as np,random,time,json,collections,itertools,math
from pathlib import Path
from r122_bank import Bank,make,queries
from r120_bnb import bits,dom
from r108_diverse import verify
from r123_repair import lp
P=Path(__file__).parent
def tabu(E,d,seed,seconds=1.5):
 t=time.perf_counter();rng=np.random.default_rng(seed);A=E.A;B=E.b;n,k,m=A.shape;ids=np.arange(n);allowed=E.allowed(d);free=np.flatnonzero(allowed.sum(axis=1)>1)
 if not len(free):
  p=allowed.argmax(axis=1).tolist();return p if verify(E.c,p) else None,0
 # normalize by typical change per row, not total capacity. Logical constraints get their own weight.
 scale=np.maximum(1.,np.mean(A.max(axis=1)-A.min(axis=1),axis=0));scale[len(E.c[1]):]=1
 p=np.array([rng.choice(np.flatnonzero(a)) for a in allowed]);best=p.copy();bestscore=float('inf');steps=0;last=0;w=np.ones(m);tab=np.zeros((n,k),dtype=np.int64);load=A[ids,p].sum(axis=0)
 while time.perf_counter()-t<seconds:
  if np.all(load<=B):return p.tolist(),steps
  g=np.maximum(load-B,0)/scale;v=float(g@g)
  if v<bestscore-1e-12:bestscore=v;best=p.copy();last=steps
  if steps-last>max(40,2*len(free)):
   p=best.copy()
   for i in rng.choice(free,max(1,len(free)//15),replace=False):p[i]=rng.choice(np.flatnonzero(allowed[i]))
   load=A[ids,p].sum(axis=0);w=np.ones(m);tab[:]=0;last=steps
  if steps%max(5,len(free)//10)==0:
   w=np.minimum(w+0.6*(load>B),20);w=np.maximum(1,w*.98)
  # Score all admissible moves jointly. Only retain candidate rows that can be
  # violated by a single move. This is exact for the local objective.
  near=load+np.max(A.max(axis=1)-A.min(axis=1),axis=0)>B
  j=ids[free];delta=A[j][:,:,near]-A[j,p[j]][:,None,near]
  z=np.maximum(load[near]-B[near]+delta,0)/scale[near]
  score=(z*z*w[near]).sum(axis=2);raw=(z*z).sum(axis=2)
  ok=allowed[j].copy();ok[np.arange(len(j)),p[j]]=False
  ok&=((tab[j]<=steps)|(raw<bestscore-1e-12))
  score[~ok]=np.inf
  if not np.isfinite(score).any():tab[:]=0;steps+=1;continue
  a,b=np.unravel_index(np.argmin(score+rng.random(score.shape)*1e-10),score.shape);i=j[a];old=p[i];p[i]=b;load+=A[i,b]-A[i,old];tab[i,old]=steps+int(rng.integers(4,12));steps+=1
 return None,steps
def run():
 prev=json.load(open(P/'r123-residual-results.json'));out=[]
 for r in prev:
  n,m=r['n'],r['m']
  if n==20:continue
  c=make(n,m,791+n,r['slack']);E=Bank(c);res=[]
  for e in r['queries']:
   if e['status']!='unknown':continue
   d=tuple(e['domain']);t=time.perf_counter();p,k=tabu(E,d,7911+e['query'],1.2 if n<=250 else 2)
   if p is not None:assert verify(c,p) and all(v>>j&1 for v,j in zip(d,p))
   z=dict(query=e['query'],domain=d,status='possible' if p is not None else 'unknown',witness=p,steps=k,ms=round((time.perf_counter()-t)*1000,2));res.append(z);print('QUERY',n,z['query'],z['status'],k,flush=True)
  out.append(dict(n=n,resources=m,results=dict(collections.Counter(z['status'] for z in res)),queries=res));(P/'r124-tabu-results.json').write_text(json.dumps(out,indent=2))
if __name__=='__main__':run()
