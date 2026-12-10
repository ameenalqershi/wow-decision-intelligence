import random,collections,itertools,math,time,json,sys
from pathlib import Path
from r120_bnb import dom,bits
from r108_diverse import verify
from r109_global import fingerprint
from r126_ragged import cpw
sys.set_int_max_str_digits(0)
P=Path(__file__).parent
class Limit(Exception):pass
def fixture(n,q,seed,small=False):
 r=random.Random(seed);rows=[];cap={};nog=[];plan=[]
 while len(rows)<n:
  start=len(rows);ids=list(range(start,min(n,start+r.choice([2,3]))))
  for i in ids:
   k=r.randint(2,3 if small else 4);a=[]
   for j in range(k):
    z={('g',h):r.randint(1,9) for h in range(q)}
    z.update({('l',start,h):r.randint(1,12) for h in range(2)});a.append(z)
   rows.append(a);plan.append(r.randrange(k))
  for h in range(2):
   key=('l',start,h);cap[key]=sum(rows[i][plan[i]][key] for i in ids)+r.randint(0,4)
  if len(ids)==3:
   cl=tuple((i,frozenset([r.randrange(len(rows[i]))])) for i in ids)
   if not all(plan[i] in s for i,s in cl):nog.append(cl)
 for h in range(q):
  key=('g',h);cap[key]=sum(rows[i][j][key] for i,j in enumerate(plan))
 c=(rows,cap,nog);assert verify(c,plan);return c,plan
def frontier(V):
 V=sorted(set(V))
 if not V:return ()
 q=len(V[0])
 if q==2:
  z=[];best=math.inf
  for a,b in V:
   if b<best:z.append((a,b));best=b
  return tuple(z)
 out=[]
 for v in V:
  if not any(all(a<=b for a,b in zip(w,v)) for w in out):out.append(v)
 return tuple(out)
def combine(a,b,B,limit=20000):
 if len(a)*len(b)>limit:raise Limit('pareto_product')
 return frontier(tuple(x+y for x,y in zip(v,w)) for v in a for w in b if all(x+y<=z for x,y,z in zip(v,w,B)))
def compile(c,maxsep=4):
 rows,cap,nog=c;n=len(rows);own=collections.defaultdict(set)
 for i,r in enumerate(rows):
  for a in r:
   for k,v in a.items():
    if v:own[k].add(i)
 order=sorted(own,key=lambda k:(-len(own[k]),repr(k)))
 for q in range(1,min(maxsep,len(order))+1):
  keys=tuple(order[:q]);s=set(keys);p=list(range(n))
  def root(i):
   while p[i]!=i:p[i]=p[p[i]];i=p[i]
   return i
  def union(ids):
   ids=list(ids)
   if ids:
    a=root(ids[0])
    for i in ids[1:]:p[root(i)]=a
  for k,ids in own.items():
   if k not in s:union(ids)
  for cl in nog:union(i for i,a in cl)
  comps=collections.defaultdict(list)
  for i in range(n):comps[root(i)].append(i)
  if max(map(len,comps.values()))<=3:break
 else:raise Limit('no_small_separator')
 groups=list(comps.values());owner={i:g for g,ids in enumerate(groups) for i in ids};lc=collections.defaultdict(list);lr=collections.defaultdict(list)
 for cl in nog:lc[owner[cl[0][0]]].append(cl)
 for k,ids in own.items():
  if k not in s:lr[owner[next(iter(ids))]].append(k)
 B=tuple(cap[k] for k in keys);tables=[]
 for g,ids in enumerate(groups):
  F=[]
  for a in itertools.product(*(range(len(rows[i])) for i in ids)):
   plan=dict(zip(ids,a))
   if any(all(plan[i] in v for i,v in cl) for cl in lc[g]):continue
   u=collections.Counter()
   for i,j in plan.items():u.update(rows[i][j])
   if any(u[k]>cap[k] for k in lr[g]):continue
   F.append((a,tuple(u[k] for k in keys)))
  tables.append(F)
 return keys,B,groups,tables
def audit(c,z):
 rows,cap,nog=c;keys,B,groups,T=z;assert B==tuple(cap[k] for k in keys)
 owner={i:g for g,ids in enumerate(groups) for i in ids};assert sum(map(len,groups))==len(rows) and sorted(owner)==list(range(len(rows)))
 local=collections.defaultdict(set);clauses=collections.defaultdict(list)
 for i,r in enumerate(rows):
  for a in r:
   for k,v in a.items():
    if k not in keys and v:local[k].add(owner[i])
 assert all(len(s)==1 for s in local.values())
 lr=collections.defaultdict(list)
 for k,s in local.items():lr[next(iter(s))].append(k)
 for cl in nog:
  s={owner[i] for i,a in cl};assert len(s)==1;clauses[next(iter(s))].append(cl)
 for g,ids in enumerate(groups):
  pos={i:h for h,i in enumerate(ids)};actual={}
  for a in itertools.product(*(range(len(rows[i])) for i in ids)):
   if any(sum(rows[i][j].get(k,0) for i,j in zip(ids,a))>cap[k] for k in lr[g]):continue
   if any(all(a[pos[i]] in s for i,s in cl) for cl in clauses[g]):continue
   actual[a]=tuple(sum(rows[i][j].get(k,0) for i,j in zip(ids,a)) for k in keys)
  assert len(dict(T[g]))==len(T[g]) and actual==dict(T[g])
 return True
def local(z,d):
 keys,B,groups,T=z
 return [frontier(v for a,v in F if all(d[i]>>j&1 for i,j in zip(ids,a))) for ids,F in zip(groups,T)]
def classify(z,d,seconds=.5):
 t=time.perf_counter();keys,B,groups,T=z;q=len(B);F=local(z,d)
 if any(not a for a in F):return 'impossible','local_empty',0
 mn=tuple(sum(min(v[k] for v in a) for a in F) for k in range(q))
 if any(a>b for a,b in zip(mn,B)):return 'impossible','coordinate_bound',0
 # Sufficient construction: any combination of compatible local vectors inside the caps.
 for w in [tuple(1 for _ in B)]+[tuple(8 if k==j else 1 for k in range(q)) for j in range(q)]:
  a=[min(g,key=lambda v:sum(x*y for x,y in zip(w,v))) for g in F]
  if all(sum(v[k] for v in a)<=B[k] for k in range(q)):return 'possible','constructive',0
 R=((0,)*q,);peak=1
 # Normalize against remaining mandatory minima to reduce state size.
 mins=[tuple(min(v[k] for v in a) for k in range(q)) for a in F];b=tuple(x-y for x,y in zip(B,mn))
 for a,m in zip(F,mins):
  a=tuple(tuple(v-w for v,w in zip(x,m)) for x in a)
  try:R=combine(R,a,b,100000)
  except Limit:return 'unknown','pareto_product',peak
  if not R:return 'impossible','pareto_exact',peak
  peak=max(peak,len(R))
  if time.perf_counter()-t>seconds:return 'unknown','time',peak
 return 'possible','pareto_exact',peak
def count(c,z,seconds=3,cap=40000):
 # Count distinct rectangles, not assignment witnesses; local rectangles grouped by Pareto signature.
 t=time.perf_counter();keys,B,groups,T=z;q=len(B);states={((0,)*q,):1};peak=1
 for ids,F in zip(groups,T):
  hist=collections.Counter()
  for d in itertools.product(*(range(1,(1<<len(c[0][i]))) for i in ids)):
   a=frontier(v for p,v in F if all(x>>j&1 for x,j in zip(d,p)))
   if a:hist[a]+=1
  nxt=collections.defaultdict(int)
  try:
   for a,m in states.items():
    for b,k in hist.items():
     z0=combine(a,b,B)
     if z0:nxt[z0]+=m*k
     if len(nxt)>cap or time.perf_counter()-t>seconds:raise Limit('signature_budget')
  except Limit:return None,None,peak
  states=nxt;peak=max(peak,len(states))
 x=sum(states.values());return x,math.prod(dom(c))-x,peak
def controls(c,z,base,seed):
 rng=random.Random(seed);full=dom(c);ds=[('full',full)]
 for j in range(4):
  ds.append(('positive_control',tuple(rng.randrange(1,v+1)|(1<<p) for v,p in zip(full,base))))
 for j in range(8):
  d=list(full)
  for ids,F in zip(z[2],z[3]):
   a,_=rng.choice(F)
   for i,p in zip(ids,a):
    d[i]=rng.randrange(1,full[i]+1)|(1<<p)
  ds.append(('locally_feasible',tuple(d)))
 return ds
def run():
 small=collections.Counter();out=[]
 for s in range(24):
  q=2+s%2;c,_=fixture(4+s%2,q,88121+s,True);z=compile(c);assert len(z[0])==q and audit(c,z)
  F=[p for p in itertools.product(*(range(len(r)) for r in c[0])) if verify(c,p)];full=dom(c)
  masks=[[sum(1<<j for j,p in enumerate(F) if a>>p[i]&1) for a in range(v+1)] for i,v in enumerate(full)]
  truth=0
  for d in itertools.product(*(range(1,v+1) for v in full)):
   supp=(1<<len(F))-1
   for i,a in enumerate(d):supp&=masks[i][a]
   st,_,_=classify(z,d);assert st!='unknown' and (st=='possible')==bool(supp);truth+=bool(supp)
  a,b,pk=count(c,z);assert a==truth and a+b==math.prod(full);small.update(models=1,rectangles=a+b,possible=a,impossible=b)
 print('SMALL',dict(small),flush=True)
 for n,q in [(8,2),(12,3),(20,2),(60,2),(250,3),(1000,2),(10000,3)]:
  seed=89121+n+q;c,base=fixture(n,q,seed);t=time.perf_counter();z=compile(c);build=(time.perf_counter()-t)*1000;assert len(z[0])==q
  t=time.perf_counter();assert audit(c,z);auditms=(time.perf_counter()-t)*1000
  ds=controls(c,z,base,772+n);ev=[];stats=collections.Counter();refs=collections.Counter();t=time.perf_counter()
  for kind,d in ds:
   st,route,pk=classify(z,d,1);stats[st]+=1
   if kind in ('full','positive_control'):assert st!='impossible'
   if n<=250:
    ref,p=cpw(c,d,.5);refs[ref]+=1
    if st!='unknown' and ref!='unknown':assert st==ref
   ev.append(dict(kind=kind,domain=d,status=st,route=route,peak=pk))
  queryms=(time.perf_counter()-t)*1000
  a,b,pk=count(c,z,2) if n<=60 else (None,None,0)
  row=dict(n=n,q=q,seed=seed,model=fingerprint(c),components=len(z[2]),max_component=max(map(len,z[2])),local_assignments=sum(map(len,z[3])),options=sum(map(len,c[0])),build_ms=round(build,2),audit_ms=round(auditms,2),results=dict(stats),cp=dict(refs),count_complete=a is not None,possible=None if a is None else str(a),impossible=None if b is None else str(b),count_peak=pk,query_ms=round(queryms,2));out.append(row)
  print(row,flush=True);(P/'r133-results.json').write_text(json.dumps(dict(small=dict(small),rows=out),indent=2))
  (P/f'r133-{n}-proof.json').write_text(json.dumps(dict(model=row['model'],keys=z[0],bounds=z[1],components=z[2],tables=z[3],queries=ev),separators=(',',':')))
 # genuine dense independent coefficients: no separator assumed.
 from r126_ragged import make
 for n,m in [(60,20),(250,100),(1000,200)]:
  c,_=make(n,m,18221+n,'dense')
  try:compile(c);status='compiled'
  except Limit as e:status=str(e)
  print('DENSE_RANDOM',n,m,status,flush=True)
  assert status=='no_small_separator'
if __name__=='__main__':run()
