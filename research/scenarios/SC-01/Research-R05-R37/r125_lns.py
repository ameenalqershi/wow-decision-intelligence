import numpy as np,collections,time,json,math,itertools
from pathlib import Path
from ortools.sat.python import cp_model
from r122_bank import Bank,make,queries
from r120_bnb import bits,dom
from r108_diverse import verify
from r109_global import fingerprint
P=Path(__file__).parent
def optimize(E,d,seed,seconds=2.5,initial=None):
 t=time.perf_counter();r=np.random.default_rng(seed);A=E.A;B=E.b;n,k,m=A.shape;ids=np.arange(n);allowed=E.allowed(d);free=np.flatnonzero(allowed.sum(axis=1)>1)
 if not len(free):
  p=allowed.argmax(axis=1).tolist();return p if verify(E.c,p) else None,p,0
 scale=np.maximum(1.,np.mean(A.max(axis=1)-A.min(axis=1),axis=0));scale[len(E.c[1]):]=1
 width=np.max(A.max(axis=1)-A.min(axis=1),axis=0)
 p=np.array(initial) if initial is not None else np.array([r.choice(np.flatnonzero(a)) for a in allowed])
 assert np.all(allowed[ids,p])
 load=A[ids,p].sum(axis=0);best=p.copy();bestscore=float('inf');w=np.ones(m);tab=np.zeros((n,k),dtype=np.int64);steps=0;last=0
 while time.perf_counter()-t<seconds:
  if np.all(load<=B):return p.tolist(),p.tolist(),steps
  g=np.maximum(load-B,0)/scale;v=float(g@g)
  if v<bestscore-1e-12:bestscore=v;best=p.copy();last=steps
  if steps-last>max(60,len(free)):
   p=best.copy()
   for i in r.choice(free,max(1,len(free)//25),replace=False):p[i]=r.choice(np.flatnonzero(allowed[i]))
   load=A[ids,p].sum(axis=0);w=np.ones(m);tab[:]=0;last=steps
  if steps%max(5,len(free)//15)==0:w=np.maximum(1,np.minimum(w+.8*(load>B),30)*.99)
  near=np.flatnonzero(load+width>B)
  # Gather only active rows directly; do not materialize the entire tensor per iteration.
  delta=A[free[:,None,None],np.arange(k)[None,:,None],near[None,None,:]]-A[free[:,None],p[free,None],near[None,:]][:,None,:]
  z=np.maximum(load[near]-B[near]+delta,0)/scale[near];score=(z*z*w[near]).sum(axis=2);raw=(z*z).sum(axis=2)
  ok=allowed[free].copy();ok[np.arange(len(free)),p[free]]=False;ok&=((tab[free]<=steps)|(raw<bestscore-1e-12));score[~ok]=np.inf
  if not np.isfinite(score).any():tab[:]=0;steps+=1;continue
  a,b=np.unravel_index(np.argmin(score+r.random(score.shape)*1e-10),score.shape);i=free[a];old=p[i];p[i]=b;load+=A[i,b]-A[i,old];tab[i,old]=steps+int(r.integers(4,12));steps+=1
 return None,best.tolist(),steps
def neighborhood(E,d,p,seed,budget=.6,size=55):
 t=time.perf_counter();r=np.random.default_rng(seed);A=E.A;B=E.b;n,k,m=A.shape;p=np.array(p);allowed=E.allowed(d);free=np.flatnonzero(allowed.sum(axis=1)>1);load=A[np.arange(n),p].sum(axis=0)
 if np.all(load<=B):return p.tolist(),'possible',0
 if not len(free):return None,'unknown',0
 near=np.flatnonzero(load>=B-np.maximum(1,np.max(A.max(axis=1)-A.min(axis=1),axis=0)))
 # prioritize operations whose alternatives can reduce pressure on violated or near-tight resources
 w=np.maximum(load[near]-B[near]+1,0)/np.maximum(1,B[near]);delta=A[free,p[free]][:,near]-np.where(allowed[free,:,None],A[free][:,:,near],10**8).min(axis=1)
 score=delta@w
 k=min(size,len(free));rank=free[np.argsort(-score)];chosen=set(map(int,rank[:k//2]));pool=[int(i) for i in free if i not in chosen];chosen.update(map(int,r.choice(pool,k-len(chosen),replace=False)))
 fixed=load-A[list(chosen),p[list(chosen)]].sum(axis=0)
 M=cp_model.CpModel();x={};inc=collections.defaultdict(list)
 for i in sorted(chosen):
  for j in bits(d[i]):
   v=M.new_bool_var('');x[i,j]=v;M.add_hint(v,int(p[i]==j))
   for a in np.flatnonzero(A[i,j]):inc[int(a)].append(int(A[i,j,a])*v)
  M.add_exactly_one(x[i,j] for j in bits(d[i]))
 for a in range(m):M.add(sum(inc[a])<=int(B[a]-fixed[a]))
 s=cp_model.CpSolver();s.parameters.num_search_workers=1;s.parameters.max_time_in_seconds=budget;st=s.solve(M)
 if st in (cp_model.OPTIMAL,cp_model.FEASIBLE):
  for i in chosen:p[i]=next(j for j in bits(d[i]) if s.value(x[i,j]))
  assert verify(E.c,p.tolist());return p.tolist(),'possible',k
 return None,'local_infeasible' if st==cp_model.INFEASIBLE else 'unknown',k
def solve(E,d,seed):
 t=time.perf_counter();p,h,steps=optimize(E,d,seed,2 if E.n<500 else 3)
 if p is not None:return p,'tabu',steps,(time.perf_counter()-t)*1000
 for j,size in enumerate((40,80,120)):
  p,st,k=neighborhood(E,d,h,seed+j,.55 if E.n<500 else .8,size)
  if p is not None:return p,'lns',steps,(time.perf_counter()-t)*1000
 return None,'unknown',steps,(time.perf_counter()-t)*1000
def run():
 out=[]
 for r in json.load(open(P/'r124-tabu-results.json')):
  n,m=r['n'],r['resources'];c=make(n,m,791+n,0.0);E=Bank(c);ev=[]
  for e in r['queries']:
   if e['status']!='unknown':continue
   d=tuple(e['domain']);p,path,k,ms=solve(E,d,8711+e['query'])
   if p is not None:assert verify(c,p) and all(a>>j&1 for a,j in zip(d,p))
   ev.append(dict(query=e['query'],domain=d,witness=p,path=path,steps=k,ms=round(ms,2)));print('QUERY',n,e['query'],path,round(ms,1),flush=True)
  out.append(dict(n=n,resources=m,model=fingerprint(c),results=dict(collections.Counter(e['path'] for e in ev)),queries=ev));(P/'r125-lns-results.json').write_text(json.dumps(out,indent=2))
if __name__=='__main__':run()
