import collections,itertools,random,json,time,math
from pathlib import Path
import numpy as np
from r126_ragged import make
from r108_diverse import verify
from r109_global import fingerprint
P=Path(__file__).parent
def bitids(x):return [i for i in range(x.bit_length()) if x>>i&1]
def project(hist,mask):
 z=collections.Counter()
 for a,v in hist.items():z[a&mask]+=v
 return z
def independent(hist,mask):
 ids=bitids(mask);N=sum(hist.values())
 if not N:return None
 if len(ids)<=1:return True
 h=project(hist,mask);ones=[sum(v for a,v in h.items() if a>>i&1) for i in ids]
 for bits in itertools.product((0,1),repeat=len(ids)):
  a=sum(x<<i for i,x in zip(ids,bits))
  if h[a]*N**(len(ids)-1)!=math.prod(p if x else N-p for p,x in zip(ones,bits)):return False
 return True
def interactions(hist,k):
 if not sum(hist.values()):return [],[]
 # A positive-event conjunction is supported iff some feasible signature contains it.
 f=[False]*(1<<k)
 for s,c in hist.items():
  if c:f[s]=True
 for i in range(k):
  for s in range(1<<k):
   if not s>>i&1:f[s]|=f[s|1<<i]
 minimal=[s for s in range(1,1<<k) if not f[s] and all(f[s^1<<i] for i in bitids(s))]
 indep=[True]*(1<<k)
 for s in range(1,1<<k):
  indep[s]=all(indep[s^1<<i] for i in bitids(s)) and independent(hist,s)
 pure=[s for s in range(1,1<<k) if s.bit_count()>=3 and not indep[s] and all(indep[s^1<<i] for i in bitids(s))]
 return minimal,pure
def check_hist(hist,k,mins,pure):
 # independent direct scan of feasible signatures, exact marginal counts without zeta or cached test
 for s in range(1,1<<k):
  supported=lambda q:any(v and a&q==q for a,v in hist.items())
  assert (s in mins)==(not supported(s) and all(supported(s^1<<i) for i in bitids(s)))
 for s in pure:
  ids=bitids(s);N=sum(hist.values())
  for i in ids:
   js=[j for j in ids if j!=i];counts=collections.Counter(tuple(a>>j&1 for j in js) for a,v in []) # no repeated observations
   for a,v in hist.items():counts[tuple(a>>j&1 for j in js)]+=v
   for t in itertools.product((0,1),repeat=len(js)):
    p=math.prod(sum(v for a,v in hist.items() if a>>j&1==x) for j,x in zip(js,t))
    assert counts[t]*N**(len(js)-1)==p
  assert not independent(hist,s)
def exact_small():
 stats=collections.Counter();out=[]
 for seed in range(48):
  c,p=make(5+seed%3,5,60111+seed,'dense',True)
  rows,cap,nog=c;cap={k:v+seed%4*3 for k,v in cap.items()};c=rows,cap,nog
  r=random.Random(seed);ids=[i for i,row in enumerate(rows) if len(row)>1]
  if len(ids)<2:continue
  events=[set(r.sample(range(len(rows[i])),r.randint(1,len(rows[i])-1))) for i in ids]
  hist=collections.Counter();F=[]
  for plan in itertools.product(*(range(len(a)) for a in rows)):
   if verify(c,plan):
    F.append(plan);hist[sum(1<<j for j,(i,a) in enumerate(zip(ids,events)) if plan[i] in a)]+=1
  mins,pure=interactions(hist,len(ids));check_hist(hist,len(ids),mins,pure)
  for s in mins:
   assert not any(all(p[ids[j]] in events[j] for j in bitids(s)) for p in F)
   for i in bitids(s):assert any(all(p[ids[j]] in events[j] for j in bitids(s^1<<i)) for p in F)
  stats.update(models=1,worlds=len(F),event_subsets=(1<<len(ids))-1,minimal=len(mins),high_order=sum(s.bit_count()>=3 for s in mins),pure=len(pure))
  out.append(dict(seed=60111+seed,model=fingerprint(c),ids=ids,events=[sorted(a) for a in events],hist=list(hist.items()),minimal=mins,pure=pure))
 print('SMALL',dict(stats),flush=True);(P/'r134-small.json').write_text(json.dumps(dict(stats=dict(stats),models=out)))
def parity():
 out=[]
 for k in (3,4,5,6,8,10):
  # Exact global model: parity is a logical relation, unrelated dense resource rows
  # vary by option but are slack so they do not alter the parity truth table.
  r=random.Random(200+k);rows=[[{('r',h):r.randrange(1,25) for h in range(8)} for j in range(2)] for i in range(k)]
  cap={('r',h):sum(max(z['r',h] for z in a) for a in rows) for h in range(8)}
  nog=[tuple((i,frozenset([j])) for i,j in enumerate(p)) for p in itertools.product((0,1),repeat=k) if sum(p)%2]
  c=rows,cap,nog;hist=collections.Counter(sum(j<<i for i,j in enumerate(p)) for p in itertools.product((0,1),repeat=k) if verify(c,p))
  mins,pure=interactions(hist,k);check_hist(hist,k,mins,pure);assert pure==[(1<<k)-1] and len(hist)==2**(k-1)
  row=dict(rank=k,worlds=sum(hist.values()),proper_subsets=(1<<k)-2,pure=pure,model=fingerprint(c));out.append(row);print('PARITY',row,flush=True)
 (P/'r134-parity.json').write_text(json.dumps(out))
def cube(c,base,ids,alts):
 rows,cap,nog=c;keys=list(cap);load=collections.Counter()
 for i,j in enumerate(base):load.update(rows[i][j])
 A=np.array([[rows[i][j].get(k,0)-rows[i][base[i]].get(k,0) for k in keys] for i,j in zip(ids,alts)],dtype=np.int32)
 B=np.array([cap[k]-load[k] for k in keys],dtype=np.int64);k=len(ids);N=1<<k
 # enumerate every combination of these alternatives with all outside operations held fixed
 X=((np.arange(N)[:,None]>>np.arange(k))&1).astype(np.int32);ok=np.all(X@A<=B,axis=1)
 pos={i:h for h,i in enumerate(ids)}
 for cl in nog:
  if any(i not in pos and base[i] not in a for i,a in cl):continue
  bad=np.ones(N,dtype=bool)
  for i,a in cl:
   if i in pos:
    h=pos[i];bad&=np.where(X[:,h],alts[h] in a,base[i] in a)
  ok&=~bad
 return {int(i):1 for i in np.flatnonzero(ok)}
def large():
 out=[]
 for n,m,profile in [(60,20,'dense'),(250,100,'dense'),(1000,200,'dense'),(10000,100,'sparse')]:
  c,p=make(n,m,78111+n,profile);rows,cap,nog=c;keys=list(cap)
  # Paired slack stress variants: original capacities and +18 units (synthetic scenario,
  # not an alteration of a discovered relationship).
  for slack in (0,18):
   c=rows,{k:v+slack for k,v in cap.items()},nog;assert verify(c,p);rng=random.Random(771+n+slack);t=time.perf_counter()
   load=collections.Counter()
   for i,j in enumerate(p):load.update(rows[i][j])
   rem={k:c[1][k]-load[k] for k in keys};stats=collections.Counter();ev=[];seen=set()
   # Rank candidates by pressure on a chosen resource. Prefer individually resource-feasible moves.
   for target in rng.sample(keys,min(8,len(keys))):
    pool=[]
    for i,row in enumerate(rows):
     best=None
     for j,a in enumerate(row):
      if j==p[i]:continue
      b=row[p[i]];gain=a.get(target,0)-b.get(target,0)
      if gain<=0:continue
      excess=sum(max(0,a.get(k,0)-b.get(k,0)-rem[k]) for k in a)
      v=(excess,-gain,j)
      if best is None or v<best:best=v
     if best is not None:pool.append((best[0],best[1],i,best[2]))
    rng.shuffle(pool);pool.sort(key=lambda a:a[0]);pool=pool[:min(36,len(pool))]
    if len(pool)<6:continue
    for trial in range(3):
     k=min(len(pool),8+trial);sel=rng.sample(pool,k);ids=[a[2] for a in sel];alts=[a[3] for a in sel]
     hist=cube(c,p,ids,alts);mins,pure=interactions(hist,k);check_hist(hist,k,mins,pure)
     stats.update(cubes=1,assignments=1<<k,feasible=len(hist),minimal=len(mins),high_order=sum(s.bit_count()>=3 for s in mins),pure=len(pure))
     # independent raw sparse verifier for every cube signature on one cube per network/variant,
     # all high-order minimal relations are independently checked by reconstructing witness plans.
     if stats['cubes']==1:
      for s in range(1<<k):
       q=p.copy()
       for h in bitids(s):q[ids[h]]=alts[h]
       assert verify(c,q)==(s in hist)
      stats['raw_world_checks']+=1<<k
     for s in mins:
      if s.bit_count()<3:continue
      sig=tuple(sorted((ids[h],alts[h]) for h in bitids(s)))
      if sig in seen:continue
      seen.add(sig)
      # Independent raw verification of all completions satisfying the conjunction,
      # not just the direct flip. Verify one deletion witness per element.
      for mask in range(1<<k):
       if mask&s!=s:continue
       q=p.copy()
       for h in bitids(mask):q[ids[h]]=alts[h]
       assert not verify(c,q);stats['raw_world_checks']+=1
      ww=[]
      for h in bitids(s):
       v=next(v for v in hist if v&(s^1<<h)==s^1<<h)
       q=p.copy()
       for j in bitids(v):q[ids[j]]=alts[j]
       assert verify(c,q);ww.append([h,v]);stats['raw_world_checks']+=1
      ev.append(dict(ids=ids,alternatives=alts,mask=s,witnesses=ww))
   row=dict(n=n,m=m,profile=profile,slack=slack,model=fingerprint(c),**dict(stats),unique_high_order=len(ev),ranks=dict(collections.Counter(e['mask'].bit_count() for e in ev)),ms=round((time.perf_counter()-t)*1000,2));out.append(row);print('LARGE',row,flush=True)
   (P/f'r134-{n}-{slack}-evidence.json').write_text(json.dumps(dict(model=row['model'],base=p,relations=ev),separators=(',',':')))
   (P/'r134-large.json').write_text(json.dumps(out,indent=2))
if __name__=='__main__':exact_small();parity();large()
