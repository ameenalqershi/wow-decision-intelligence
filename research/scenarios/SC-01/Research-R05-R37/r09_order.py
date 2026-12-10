import json,time,itertools,random,math
from pathlib import Path
import numpy as np
from r08_graph import energy
P=Path(__file__).parent
def oracle(es,lf,p):
 n=len(p);orders=[]
 for perm in itertools.permutations(range(n)):
  t=0
  for i in perm:
   t=max(t,es[i])+p[i]
   if t>lf[i]:break
  else:orders.append(perm)
 return orders
def propagate(es,lf,p):
 es=list(map(int,es));lf=list(map(int,lf));p=list(map(int,p));n=len(p);edges=set()
 # Necessary pairwise order test; tighten both directions of time bounds.
 for _ in range(n*n+1):
  changed=False
  if any(es[i]+p[i]>lf[i] for i in range(n)):return False,edges,es,lf
  for i in range(n):
   for j in range(i+1,n):
    ij=max(es[j],es[i]+p[i])+p[j]<=lf[j]
    ji=max(es[i],es[j]+p[j])+p[i]<=lf[i]
    if not ij and not ji:return False,edges,es,lf
    for a,b,forced in [(j,i,not ij),(i,j,not ji)]:
     if forced:
      if (a,b) not in edges:edges.add((a,b));changed=True
      x=max(es[b],es[a]+p[a]);y=min(lf[a],lf[b]-p[b])
      if x!=es[b] or y!=lf[a]:es[b]=x;lf[a]=y;changed=True
  if not changed:return True,edges,es,lf
 raise AssertionError('propagation limit')
def dp(es,lf,p,edges=(),first=None,last=None):
 n=len(p);N=1<<n;pre=[0]*n
 for i,j in edges:pre[j]|=1<<i
 # Earliest achievable completion of each subset, exact under fixed order restrictions.
 a=[math.inf]*N;a[0]=0
 for mask in range(N):
  if math.isinf(a[mask]):continue
  for j in range(n):
   bit=1<<j
   if mask&bit or pre[j]&~mask or (first is not None and not mask and j!=first) or (last is not None and j==last and mask!=N-1-bit):continue
   t=max(a[mask],int(es[j]))+int(p[j])
   if t<=lf[j] and t<a[mask|bit]:a[mask|bit]=t
 return math.isfinite(a[-1])
def audit(seed,count,original=False):
 rng=np.random.default_rng(seed);r=dict(cases=count,feasible=0,infeasible=0,energy_tp=0,pair_energy_tp=0,exact_tp=0,false_positive=0,forced_pairs=0,exact_forced_pairs=0,not_first=0,not_last=0,misses_recovered=0);st=time.perf_counter();miss=[]
 for _ in range(count):
  n=int(rng.integers(2,6 if original else 8));p=rng.integers(1,5,n);es=rng.integers(0,6,n);lf=es+p+rng.integers(0,5,n)
  sols=oracle(es,lf,p);truth=bool(sols);r['feasible' if truth else 'infeasible']+=1
  en=bool(energy(es,lf,p,np.zeros(n,dtype=int)))
  ok,edges,a,b=propagate(es,lf,p)
  hybrid=not ok or bool(energy(np.array(a),np.array(b),p,np.zeros(n,dtype=int)))
  exact=dp(es,lf,p)
  assert exact==truth and not(truth and (en or hybrid))
  if not truth:
   r['energy_tp']+=en;r['pair_energy_tp']+=hybrid or en;r['exact_tp']+=not exact
   if not en:r['misses_recovered']+=not exact;miss.append(dict(es=es.tolist(),lf=lf.tolist(),p=p.tolist(),pair_or_energy=bool(hybrid)))
  else:
   true_edges={(i,j) for i in range(n) for j in range(n) if i!=j and all(s.index(i)<s.index(j) for s in sols)}
   assert edges<=true_edges
   exact_edges={(i,j) for i in range(n) for j in range(n) if i!=j and not dp(es,lf,p,[(j,i)])}
   assert exact_edges==true_edges
   nf={i for i in range(n) if not dp(es,lf,p,first=i)};nl={i for i in range(n) if not dp(es,lf,p,last=i)}
   assert nf==set(range(n))-{s[0] for s in sols} and nl==set(range(n))-{s[-1] for s in sols}
   r['forced_pairs']+=len(edges);r['exact_forced_pairs']+=len(exact_edges);r['not_first']+=len(nf);r['not_last']+=len(nl)
 r['elapsed_ms']=round((time.perf_counter()-st)*1000,2);r['missed_by_energy']=miss;return r
if __name__=='__main__':
 rows=[audit(444,300,True),audit(9187,1000)]
 (P/'r09-order-results.json').write_text(json.dumps(rows,indent=2))
 for r in rows:print(json.dumps({k:v for k,v in r.items() if k!='missed_by_energy'}),flush=True)
