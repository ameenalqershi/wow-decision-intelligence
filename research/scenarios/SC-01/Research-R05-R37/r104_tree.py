import numpy as np,heapq,itertools,time,json,random,resource
from pathlib import Path
P=Path(__file__).parent
class TooWide(Exception):pass
def decomposition(n,factors,limit=10):
 adj=[set() for _ in range(n)]
 for scope,_ in factors:
  for i in scope:adj[i].update(j for j in scope if i!=j)
 heap=[(len(a),i) for i,a in enumerate(adj)];heapq.heapify(heap);live=[True]*n;order=[];bags=[]
 while heap:
  d,v=heapq.heappop(heap)
  if not live[v] or d!=len(adj[v]):continue
  if d>limit:raise TooWide(d)
  nb=adj[v].copy();bags.append((v,tuple(sorted(nb))));order.append(v);live[v]=False
  for x in nb:
   adj[x].discard(v);adj[x].update(nb-{x});heapq.heappush(heap,(len(adj[x]),x))
  adj[v].clear()
 assert len(order)==n
 rank={v:i for i,v in enumerate(order)};parent=[];scopes=[]
 for v,nb in bags:
  parent.append(min((rank[j] for j in nb),default=-1));scopes.append((v,)+nb)
 for i,p in enumerate(parent):
  if p>=0:assert p>i and set(scopes[i][1:])<=set(scopes[p])
 # Factor coverage + running intersection follows from each eliminated separator contained in parent.
 for s,_ in factors:assert set(s)<=set(scopes[min(rank[v] for v in s)])
 return order,rank,scopes,parent
def infer(n,factors,d=2,limit=10,max_cells=12000000,queries=()):
 t=time.perf_counter()
 try:order,rank,bags,parent=decomposition(n,factors,limit)
 except TooWide as e:return dict(status='unknown_width',lower_encountered=e.args[0])
 cells=sum(d**len(b) for b in bags)
 if cells>max_cells:return dict(status='unknown_budget',cells=cells)
 width=max(map(len,bags))-1;children=[[] for _ in bags];local=[np.ones(d**len(b),bool) for b in bags]
 # projection from one bag to ordered tuple scope
 def projection(b,s):
  a=np.arange(d**len(b),dtype=np.int64);return sum(((a//(d**b.index(v)))%d)*d**j for j,v in enumerate(s)) if s else np.zeros(len(a),np.int64)
 def project(b,valid,s):
  out=np.zeros(d**len(s),bool);out[projection(b,s)[valid]]=True;return out
 for s,allowed in factors:
  i=min(rank[v] for v in s);a=np.zeros(d**len(s),bool);a[list(allowed)]=True;local[i]&=a[projection(bags[i],s)]
 up=[];inside=[];seps=[];roots=[]
 for i,b in enumerate(bags):
  v=local[i].copy()
  for j in children[i]:v&=up[j][projection(b,seps[j])]
  inside.append(v);p=parent[i];sep=b[1:] if p>=0 else ();seps.append(sep);up.append(project(b,v,sep))
  if p>=0:children[p].append(i)
  else:roots.append(i)
 if any(not up[i][0] for i in roots):return dict(status='inconsistent',width=width,cells=cells,elapsed_ms=round((time.perf_counter()-t)*1000,2))
 down=[None]*n;poss=np.zeros((n,d),bool);global_bags=[None]*n
 for i in roots:down[i]=np.array([True])
 for i in range(n-1,-1,-1):
  b=bags[i];outer=local[i]&down[i][projection(b,seps[i])]
  # failed message count supports high-degree bags without quadratic rescanning
  bad=np.zeros(len(outer),dtype=np.int32)
  for j in children[i]:bad+=~up[j][projection(b,seps[j])]
  valid=outer&(bad==0);global_bags[i]=valid;poss[order[i]]=project(b,valid,(order[i],))
  for j in children[i]:
   fail=~up[j][projection(b,seps[j])];down[j]=project(b,outer&(bad==fail),seps[j])
 assert poss.any(axis=1).all()
 qp=[]
 for s in queries:
  i=min(rank[v] for v in s)
  if not set(s)<=set(bags[i]):qp.append(None)
  else:qp.append(np.flatnonzero(project(bags[i],global_bags[i],s)).tolist())
 return dict(status='consistent',width=width,cells=cells,possible=poss,query_possible=qp,roots=len(roots),elapsed_ms=round((time.perf_counter()-t)*1000,2))
def brute(n,f,d,queries):
 worlds=[]
 for x in itertools.product(range(d),repeat=n):
  if all(sum(x[v]*d**i for i,v in enumerate(s)) in a for s,a in f):worlds.append(x)
 if not worlds:return None,None
 p=np.zeros((n,d),bool)
 for x in worlds:
  for i,a in enumerate(x):p[i,a]=True
 return p,[sorted({sum(x[v]*d**i for i,v in enumerate(s)) for x in worlds}) for s in queries]
def planted(n,w,d,seed,style):
 rng=random.Random(seed);perm=list(range(n));rng.shuffle(perm);hidden=[rng.randrange(d) for _ in range(n)];f=[]
 # Dense overlapping local bags, distinct random variable IDs.
 step=1 if style=='chain' else max(1,w-2)
 for start in range(0,n-w+1,step):
  s=tuple(perm[start:start+w]);truth=sum(hidden[v]*d**i for i,v in enumerate(s));a={z for z in range(d**w) if rng.random()<.25}|{truth}
  f.append((s,a))
 if (n-w)%step:
  s=tuple(perm[-w:]);truth=sum(hidden[v]*d**i for i,v in enumerate(s));f.append((s,{truth}))
 return f,hidden
def audit():
 rng=random.Random(551);checks=0;consistent=0;query_checks=0
 for d,n,count in [(2,7,120),(3,6,60)]:
  for z in range(count):
   f=[]
   for _ in range(8):
    s=tuple(rng.sample(range(n),rng.randrange(1,4)));a={j for j in range(d**len(s)) if rng.random()<.65};f.append((s,a))
   q=[s for s,_ in f];p,b=brute(n,f,d,q);a=infer(n,f,d,queries=q)
   assert (a['status']=='consistent')==(p is not None)
   if p is not None:
    assert np.array_equal(a['possible'],p) and a['query_possible']==b;consistent+=1;query_checks+=len(q)
   checks+=1
 rows=[]
 for n,w,d,style in [(1000,4,3,'chain'),(10000,5,2,'chain'),(50000,4,2,'chain'),(100000,3,2,'chain'),(10000,7,2,'blocks')]:
  f,h=planted(n,w,d,777,style);r=infer(n,f,d,queries=[s for s,_ in f[::max(1,len(f)//100)]])
  assert r['status']=='consistent';p=r.pop('possible');q=r.pop('query_possible');assert all(p[i,v] for i,v in enumerate(h))
  for (s,a),out in zip(f[::max(1,len(f)//100)],q):assert set(out)<=a and sum(h[v]*d**j for j,v in enumerate(s)) in out
  row=dict(n=n,constraints=len(f),arity=w,domain=d,style=style,certain=int((p.sum(axis=1)==1).sum()),ambiguous=int((p.sum(axis=1)>1).sum()),sample_query_checks=len(q),**r,peak_rss_kib=resource.getrusage(resource.RUSAGE_SELF).ru_maxrss)
  rows.append(row);print(json.dumps(row),flush=True)
 # Dense clique: explicit budget rejection, not inferred inconsistency.
 f=[((i,j),set(range(4))) for i in range(40) for j in range(i+1,40)];blocked=infer(40,f);assert blocked['status']=='unknown_width'
 out=dict(brute_cases=checks,consistent_cases=consistent,query_checks=query_checks,rows=rows,dense_budget=blocked)
 (P/'r104-tree-results.json').write_text(json.dumps(out,indent=2));print('AUDIT',checks,consistent,query_checks,blocked,flush=True)
if __name__=='__main__':audit()
