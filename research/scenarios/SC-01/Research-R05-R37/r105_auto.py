import json,time,itertools,random,math,heapq,collections,resource
from pathlib import Path
P=Path(__file__).parent
class Limit(Exception):pass
def compress(n,factors):
 incidence=[[] for _ in range(n)]
 for j,(s,a) in enumerate(factors):
  for v in s:incidence[v].append(j)
 groups=[];keys={};gid=[None]*n
 for v,inc in enumerate(incidence):
  # Isolated variables remain separate, even though they have identical empty incidence.
  k=tuple(inc) if inc else (-1-v,)
  g=keys.get(k)
  if g is None:g=len(groups);keys[k]=g;groups.append([])
  groups[g].append(v);gid[v]=g
 domains=[None]*len(groups);encoded=[]
 for s,rows in factors:
  pos={v:i for i,v in enumerate(s)};gs=tuple(sorted({gid[v] for v in s}))
  ix=[tuple(pos[v] for v in groups[g]) for g in gs]
  vals=[tuple(tuple(r[i] for i in z) for z in ix) for r in rows]
  for j,g in enumerate(gs):
   a={r[j] for r in vals};domains[g]=a if domains[g] is None else domains[g]&a
  encoded.append((gs,vals))
 if any(a is not None and not a for a in domains):return None
 domains=[sorted(a) if a is not None else [(0,),(1,)] for a in domains]
 codes=[{v:i for i,v in enumerate(a)} for a in domains]
 out=[]
 for gs,rows in encoded:
  vals={tuple(codes[g][v] for g,v in zip(gs,r)) for r in rows if all(v in codes[g] for g,v in zip(gs,r))}
  if not vals:return None
  out.append((gs,vals))
 # All original variables binary. No grouping of unobserved isolated variables.
 for g,inc in enumerate(groups):
  if not incidence[inc[0]]:out.append(((g,),{(0,),(1,)}))
 return groups,domains,out
def ordering(n,f,domains,mode,widthcap=40):
 adj=[set() for _ in range(n)]
 for s,a in f:
  if len(s)>widthcap+1:raise Limit('scope_width')
  for v in s:adj[v].update(j for j in s if j!=v)
 live=[True]*n;version=[0]*n;heap=[]
 def cost(v):
  nb=adj[v];d=len(nb)
  if mode=='degree':return (d,v)
  if mode=='weighted':return (sum(math.log2(len(domains[j])) for j in nb)+math.log2(len(domains[v])),d,v)
  fill=sum(y not in adj[x] for x,y in itertools.combinations(nb,2))
  return (fill,d,v)
 def put(v):
  version[v]+=1;heapq.heappush(heap,(cost(v),version[v],v))
 for v in range(n):put(v)
 order=[];bags=[]
 while heap:
  _,z,v=heapq.heappop(heap)
  if not live[v] or version[v]!=z:continue
  nb=adj[v].copy()
  if len(nb)>widthcap:raise Limit('bag_width')
  order.append(v);bags.append((v,)+tuple(sorted(nb)));live[v]=False
  affected=nb.copy()
  if mode=='fill':
   for j in nb:affected.update(adj[j])
  for j in nb:adj[j].discard(v);adj[j].update(nb-{j})
  adj[v].clear()
  for j in affected:
   if live[j]:put(j)
 return order,bags
def proj(s,a,t):
 ix=[s.index(v) for v in t];return {tuple(r[j] for j in ix) for r in a}
def join(s,a,t,b,cap):
 ix=[s.index(v) for v in s if v in set(t)];iy=[t.index(s[j]) for j in ix];extra=[j for j,v in enumerate(t) if v not in set(s)]
 h=collections.defaultdict(list)
 for r in b:h[tuple(r[j] for j in iy)].append(tuple(r[j] for j in extra))
 out=set()
 for r in a:
  for q in h.get(tuple(r[j] for j in ix),()):
   out.add(r+q)
   if len(out)>cap:raise Limit('join_rows')
 return s+tuple(t[j] for j in extra),out
def infer(n,f,mode='weighted',cap=50000,totalcap=2000000):
 t=time.perf_counter()
 try:
  c=compress(n,f)
  if c is None:return dict(status='inconsistent',ms=round((time.perf_counter()-t)*1000,2))
  groups,dom,ff=c;ng=len(groups);order,bags=ordering(ng,ff,dom,mode);rank={v:i for i,v in enumerate(order)}
  buckets=[[] for _ in groups];parents=[];local=[];messages=[];total=0;peak=0;original=[]
  for k,(s,a) in enumerate(ff):
   i=min(rank[v] for v in s);assert set(s)<=set(bags[i]);buckets[i].append((s,a));original.append(i)
  for i,(v,*sep) in enumerate(bags):
   fs=sorted(buckets[i],key=lambda z:len(z[1]));assert fs
   s,a=fs[0]
   for q,b in fs[1:]:
    s,a=join(s,a,q,b,cap);peak=max(peak,len(a))
    if not a:return dict(status='inconsistent',ms=round((time.perf_counter()-t)*1000,2))
   assert set(s)==set(bags[i]);local.append((s,a));total+=len(a);peak=max(peak,len(a))
   if total>totalcap:raise Limit('total_rows')
   ss=tuple(sep);msg=proj(s,a,ss);messages.append(msg);p=min((rank[x] for x in ss),default=-1);parents.append(p)
   if p>=0:
    assert set(ss)<=set(bags[p]);buckets[p].append((ss,msg))
  # Backward pass: each locally feasible tuple must agree with a globally supported parent tuple.
  glob=[None]*ng
  for i in range(ng-1,-1,-1):
   s,a=local[i];p=parents[i]
   if p>=0:
    ss=bags[i][1:];ps,pa=glob[p];good=proj(ps,pa,ss);ix=[s.index(v) for v in ss];a={r for r in a if tuple(r[j] for j in ix) in good}
   assert a;glob[i]=(s,a)
  possibilities=[set() for _ in range(n)];retained=[]
  for g,vs in enumerate(groups):
   s,a=glob[rank[g]];vals={r[s.index(g)] for r in a}
   for j,v in enumerate(vs):possibilities[v]={dom[g][x][j] for x in vals}
  # Return exact globally supported original tuples, not just marginals.
  for (gs,a),i,(s0,rows0) in zip(ff,original,f):
   s,b=glob[i];support=proj(s,b,gs);valid={tuple(dom[g][v] for g,v in zip(gs,r)) for r in support}
   pos={v:j for j,v in enumerate(s0)};ix=[tuple(pos[v] for v in groups[g]) for g in gs]
   retained.append({r for r in rows0 if tuple(tuple(r[j] for j in z) for z in ix) in valid})
  return dict(status='consistent',groups=ng,width=max(map(len,bags))-1,max_original_bag=max(sum(len(groups[g]) for g in b) for b in bags),peak_rows=peak,total_rows=total,poss=possibilities,retained=retained,ms=round((time.perf_counter()-t)*1000,2))
 except Limit as e:return dict(status='unknown',reason=str(e),ms=round((time.perf_counter()-t)*1000,2))
def brute(n,f):
 worlds=[w for w in itertools.product((0,1),repeat=n) if all(tuple(w[v] for v in s) in a for s,a in f)]
 if not worlds:return None,None
 return [{w[v] for w in worlds} for v in range(n)],[{tuple(w[v] for v in s) for w in worlds} for s,a in f]
def generate(bags,k,seed):
 rng=random.Random(seed);n=(2*bags+1)*k;perm=list(range(n));rng.shuffle(perm);f=[];abstract=[]
 for i in range(bags):
  g=[tuple(perm[j*k:(j+1)*k]) for j in (2*i,2*i+1,2*i+2)]
  a=[{p for p in itertools.product((0,1),repeat=2) if rng.random()<.6}|{(0,0)} for _ in range(3)]
  if i==0:a[0]={p for p in a[0] if p[0]==0}
  for (x,y),r in zip([(0,1),(1,2),(0,2)],a):f.append((g[x]+g[y],{(v,)*k+(w,)*k for v,w in r}))
  abstract.append(a)
 # independent chain DP yields exact projected relation supports; no hidden decomposition given to solver.
 triples=[{(a,b,c) for a,b,c in itertools.product((0,1),repeat=3) if (a,b) in q[0] and (b,c) in q[1] and (a,c) in q[2]} for q in abstract]
 fw=[{0,1}]
 for q in triples:fw.append({c for a,b,c in q if a in fw[-1]})
 bw=[None]*(bags+1);bw[-1]={0,1}
 for i in range(bags-1,-1,-1):bw[i]={a for a,b,c in triples[i] if c in bw[i+1]}
 truth=[]
 for i,q in enumerate(triples):
  t=[(a,b,c) for a,b,c in q if a in fw[i] and c in bw[i+1]]
  for x,y in [(0,1),(1,2),(0,2)]:truth.append({(r[x],)*k+(r[y],)*k for r in t})
 ix=list(range(len(f)));rng.shuffle(ix);return n,[f[i] for i in ix],[truth[i] for i in ix]
def run():
 rng=random.Random(557);checks=0
 for n in (5,7,9):
  for j in range(50):
   f=[]
   for _ in range(8):
    s=tuple(rng.sample(range(n),rng.randrange(1,4)));a={p for p in itertools.product((0,1),repeat=len(s)) if rng.random()<.7};f.append((s,a))
   p,t=brute(n,f)
   for mode in ('degree','weighted','fill'):
    r=infer(n,f,mode);assert (r['status']=='consistent')==(p is not None),(n,j,r)
    if p is not None:assert r['poss']==p and r['retained']==t
    checks+=1
 print('BRUTE',checks,flush=True);rows=[]
 for bags,k in [(100,3),(1000,10),(1000,50),(200,200)]:
  n,f,t=generate(bags,k,77)
  for mode in ('degree','weighted','fill'):
   r=infer(n,f,mode);assert r['status']=='consistent' and r.pop('retained')==t
   poss=r.pop('poss');expected=[set() for _ in range(n)]
   for (s,a) in zip([x[0] for x in f],t):
    for z in a:
     for v,val in zip(s,z):expected[v].add(val)
   assert expected==poss
   rec=dict(n=n,relations=len(f),arity=2*k,mode=mode,all_tuple_supports_match=True,**r,peak_rss_kib=resource.getrusage(resource.RUSAGE_SELF).ru_maxrss);rows.append(rec);print(json.dumps(rec),flush=True)
  (P/'r105-auto-results.json').write_text(json.dumps(dict(brute_checks=checks,rows=rows),indent=2))
if __name__=='__main__':run()
