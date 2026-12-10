import json,time,resource,sys,collections
from pathlib import Path
import numpy as np
P=Path(__file__).parent
def csr(n,u,v):
 ix=np.argsort(u,kind='stable')
 return np.r_[0,np.cumsum(np.bincount(u,minlength=n))].tolist(),v[ix].tolist()
def graph(n,u,v):
 assert len(u)==len(v) and np.all((u>=0)&(u<n)&(v>=0)&(v<n))
 off,ch=csr(n,u,v); rev,parents=csr(n,v,u)
 deg=np.bincount(v,minlength=n).tolist();queue=[i for i,d in enumerate(deg) if not d];k=0
 while k<len(queue):
  i=queue[k];k+=1
  for j in ch[off[i]:off[i+1]]:
   deg[j]-=1
   if not deg[j]:queue.append(j)
 # Residual includes cyclic components AND downstream vertices. Kosaraju on residual only.
 residual=np.asarray(deg)>0;seen=bytearray(n);finish=[]
 for i in np.flatnonzero(residual):
  i=int(i)
  if seen[i]:continue
  seen[i]=1;stack=[(i,off[i])]
  while stack:
   a,p=stack[-1]
   if p==off[a+1]:finish.append(a);stack.pop();continue
   b=ch[p];stack[-1]=(a,p+1)
   if residual[b] and not seen[b]:seen[b]=1;stack.append((b,off[b]))
 seen=bytearray(n);cycles=[]
 for a in reversed(finish):
  if seen[a]:continue
  seen[a]=1;stack=[a];group=[]
  while stack:
   i=stack.pop();group.append(i)
   for j in parents[rev[i]:rev[i+1]]:
    if residual[j] and not seen[j]:seen[j]=1;stack.append(j)
  if len(group)>1 or a in ch[off[a]:off[a+1]]:cycles.append(sorted(group))
 return queue,cycles,int(residual.sum()),off,ch
def propagate(n,u,v,p,release,hard):
 order,cycles,blocked,off,ch=graph(n,u,v)
 if cycles:return dict(cycles=cycles,blocked=blocked)
 es=release.astype(np.int64).tolist();lf=hard.astype(np.int64).tolist();pp=p.tolist();cause=[-1]*n
 for i in order:
  e=es[i]+pp[i]
  for j in ch[off[i]:off[i+1]]:
   if e>es[j]:es[j]=e;cause[j]=i
 for i in reversed(order):
  for j in ch[off[i]:off[i+1]]:lf[i]=min(lf[i],lf[j]-pp[j])
 bad=np.flatnonzero(np.asarray(es)+p>hard)
 witnesses=[]
 for i in bad:
  path=[int(i)];a=int(i)
  while cause[a]>=0:a=cause[a];path.append(a)
  witnesses.append(dict(operation=int(i),path=path[::-1],earliest_finish=es[i]+pp[i],hard=int(hard[i])))
 return dict(cycles=[],blocked=0,witnesses=witnesses,es=np.asarray(es),lf=np.asarray(lf))
def make(n,seed):
 rng=np.random.default_rng(seed);width=10;ids=np.arange(n,dtype=np.int64);base=ids[ids%width>=2]
 u=np.r_[base-1,base-2];v=np.r_[base,base]
 # Explicit branching/merging plus cross-order dependencies into next block.
 cross=ids[(ids%width==0)&(ids>=width)]
 u=np.r_[u,cross-1];v=np.r_[v,cross]
 p=rng.integers(1,6,n,dtype=np.int64);release=np.zeros(n,dtype=np.int64);hard=np.full(n,n*6+100,dtype=np.int64)
 return rng,u,v,p,release,hard
def independent_scc(n,u,v):
 adj=[[] for _ in range(n)]
 for a,b in zip(u,v):adj[a].append(b)
 reach=[]
 for i in range(n):
  s={i};q=[i]
  for a in q:
   for b in adj[a]:
    if b not in s:s.add(b);q.append(b)
  reach.append(s)
 seen=set();out=[]
 for i in range(n):
  if i in seen:continue
  g=sorted(j for j in reach[i] if i in reach[j]);seen.update(g)
  if len(g)>1 or i in adj[i]:out.append(g)
 blocked=set().union(*(reach[i] for g in out for i in g)) if out else set()
 return sorted(out),len(blocked)
def energy(es,lf,p,resource):
 # Enumerate all release/deadline endpoint pairs for small neighborhoods.
 out=[]
 for a in sorted(set(map(int,resource))):
  ix=np.flatnonzero(resource==a);best=None
  for l in sorted(set(es[ix].tolist())):
   for r in sorted(set(lf[ix].tolist())):
    if r<=l:continue
    # Required amount in interval even allowing preemption.
    work=np.maximum(0,p[ix]-np.maximum(0,l-es[ix])-np.maximum(0,lf[ix]-r))
    excess=int(work.sum())-(r-l)
    if excess>0 and (best is None or excess>best['excess']):
     best=dict(resource=a,left=l,right=r,required=int(work.sum()),capacity=r-l,excess=excess,operations=ix[work>0].tolist())
  if best:out.append(best)
 return out
def run(n,seed):
 st=time.perf_counter();rng,u,v,p,release,hard=make(n,seed)
 # Shuffle input order, do not pass planted labels to detector.
 ix=rng.permutation(len(u));u=u[ix];v=v[ix]
 a=propagate(n,u,v,p,release,hard);assert not a['cycles'] and not a['witnesses']
 # Isolated cycles within end blocks would block descendants; use separate disconnected graph to test known exact nodes.
 bases=rng.choice(np.arange(n//10)*10,20,replace=False);cu=np.r_[u,bases+4];cv=np.r_[v,bases+2]
 cyc=graph(n,cu,cv);expected=set(int(i+j) for i in bases for j in (2,3,4));actual=set(i for g in cyc[1] for i in g)
 assert expected==actual,(len(expected),len(actual))
 # Independently derived valid path length for final node using known explicit edges.
 h=hard.copy();target=n-1;h[target]=0;result=propagate(n,u,v,p,release,h);w=result['witnesses'];assert len(w)==1 and w[0]['operation']==target
 path=w[0]['path'];assert sum(int(p[i]) for i in path)==w[0]['earliest_finish']
 row=dict(n=n,edges=len(u),clean_cycles=0,cycle_expected=len(expected),cycle_detected=len(actual),cycle_components=len(cyc[1]),blocked_including_cycles=cyc[2],deadline_witness_length=len(path),deadline_witness_finish=w[0]['earliest_finish'],elapsed_ms=round((time.perf_counter()-st)*1000,2),peak_rss_kib=resource.getrusage(resource.RUSAGE_SELF).ru_maxrss)
 print(json.dumps(row),flush=True);return row
if __name__=='__main__':
 rng=np.random.default_rng(208);checks=0
 for n in (5,10,20,40):
  for _ in range(40):
   u=rng.integers(0,n,n*2);v=rng.integers(0,n,n*2);a=graph(n,u,v);b=independent_scc(n,u,v);assert (sorted(a[1]),a[2])==b;checks+=1
 print('independent_graph_checks',checks,flush=True)
 # Pairwise conflict invisible to prefix-only capacity test: both released at 3, each p=2, LF=6.
 e=energy(np.array([3,3]),np.array([6,6]),np.array([2,2]),np.array([0,0]));assert e[0]['excess']==1
 rows=[]
 for n in (5000,100000,1000000):
  rows.append(run(n,208));(P/'r08-graph-results.json').write_text(json.dumps(dict(independent_scc_checks=checks,energy_fixture=e,rows=rows),indent=2))
