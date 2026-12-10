import random,collections,itertools,json,time,math,sys
sys.set_int_max_str_digits(0)
from pathlib import Path
from r120_bnb import bits,dom
from r108_diverse import verify
from r109_global import fingerprint
P=Path(__file__).parent
def fixture(n,seed):
 r=random.Random(seed);rows=[];cap={};nog=[];plan=[];groups=[]
 while len(rows)<n:
  start=len(rows);size=min(n-start,r.choice([2,3]));ids=list(range(start,start+size));groups.append(ids);g=len(groups)
  for i in ids:
   k=r.choice([2,3,4]);row=[{('global',0):r.randint(1,13),('local',g,0):r.randint(1,19),('local',g,1):r.randint(1,17)} for j in range(k)];rows.append(row);plan.append(r.randrange(k))
  for h in range(2):
   key=('local',g,h);cap[key]=sum(rows[i][plan[i]][key] for i in ids)+r.randrange(0,5)
  if size==3:
   a=tuple((i,frozenset([r.randrange(len(rows[i]))])) for i in ids)
   if not all(plan[i] in s for i,s in a):nog.append(a)
 cap[('global',0)]=sum(rows[i][j][('global',0)] for i,j in enumerate(plan))
 c=(rows,cap,nog);assert verify(c,plan);return c
def split(c):
 rows,cap,nog=c;n=len(rows);own=collections.defaultdict(set)
 for i,r in enumerate(rows):
  for a in r:
   for k,v in a.items():
    if v:own[k].add(i)
 key=max(own,key=lambda k:len(own[k]));p=list(range(n))
 def root(i):
  while p[i]!=i:p[i]=p[p[i]];i=p[i]
  return i
 def union(a):
  a=list(a)
  if a:
   u=root(a[0])
   for i in a[1:]:p[root(i)]=u
 for k,a in own.items():
  if k!=key:union(a)
 for cl in nog:union(i for i,s in cl)
 comps=collections.defaultdict(list)
 for i in range(n):comps[root(i)].append(i)
 if max(map(len,comps.values()))>4:raise ValueError('no_small_components')
 return key,list(comps.values())
def local_table(c,key,ids):
 rows,cap,nog=c;pos={i:j for j,i in enumerate(ids)};keys=set().union(*(set(a) for i in ids for a in rows[i]))-{key};clauses=[cl for cl in nog if cl[0][0] in pos];assert all(i in pos for cl in clauses for i,a in cl)
 F=[]
 for p in itertools.product(*(range(len(rows[i])) for i in ids)):
  if any(all(p[pos[i]] in a for i,a in cl) for cl in clauses):continue
  if any(sum(rows[i][j].get(k,0) for i,j in zip(ids,p))>cap[k] for k in keys):continue
  F.append((sum(rows[i][j].get(key,0) for i,j in zip(ids,p)),p))
 F.sort();tab={}
 for d in itertools.product(*(range(1,(1<<len(rows[i]))) for i in ids)):
  tab[d]=next((s for s,p in F if all(v>>j&1 for v,j in zip(d,p))),None)
 return tab
def compile(c):
 key,comps=split(c);tables=[local_table(c,key,ids) for ids in comps];return key,comps,tables
def accepts(c,z,d):
 key,comps,tables=z;total=0
 for ids,T in zip(comps,tables):
  v=T[tuple(d[i] for i in ids)]
  if v is None:return False
  total+=v
 return total<=c[1][key]
def count(c,z,seconds=5):
 key,comps,tables=z;B=c[1][key];total=math.prod(dom(c));h=[];offset=0
 for T in tables:
  f=collections.Counter(v for v in T.values() if v is not None)
  if not f:return 0,total,0
  lo=min(f);offset+=lo;h.append({v-lo:m for v,m in f.items()})
 B-=offset
 if B<0:return 0,total,0
 # Exact polynomial coefficients via bounded DP; all arithmetic arbitrary-precision.
 t=time.perf_counter();dp={0:1};peak=1
 for g in h:
  q={}
  for v,m in dp.items():
   for a,k in g.items():
    if v+a<=B:q[v+a]=q.get(v+a,0)+m*k
  dp=q;peak=max(peak,len(dp))
  if time.perf_counter()-t>seconds:return None,None,peak
 a=sum(dp.values());return a,total-a,peak
def check(c,z):
 # Independent recomputation: for each local rectangle enumerate its actual choices,
 # directly verify local rows and original logical relations, then minimize global sum.
 key,comps,tables=z;rows,cap,nog=c;owner={i:k for k,ids in enumerate(comps) for i in ids}
 assert sorted(owner)==list(range(len(rows)))
 localkeys=collections.defaultdict(set);localcl=collections.defaultdict(list)
 for i,r in enumerate(rows):
  for a in r:
   for k,v in a.items():
    if k!=key and v:localkeys[k].add(owner[i])
 assert all(len(a)==1 for a in localkeys.values())
 by=collections.defaultdict(list)
 for k,a in localkeys.items():by[next(iter(a))].append(k)
 for cl in nog:
  a={owner[i] for i,s in cl};assert len(a)==1;localcl[next(iter(a))].append(cl)
 for g,(ids,T) in enumerate(zip(comps,tables)):
  assert len(T)==math.prod((1<<len(rows[i]))-1 for i in ids)
  for d,v in T.items():
   best=None
   for p in itertools.product(*(bits(a) for a in d)):
    choice=dict(zip(ids,p))
    if any(all(choice[i] in s for i,s in cl) for cl in localcl[g]):continue
    u=collections.Counter()
    for i,j in choice.items():u.update(rows[i][j])
    if any(u[k]>cap[k] for k in by[g]):continue
    a=u[key];best=a if best is None else min(best,a)
   assert best==v
 return True
def run():
 small=collections.Counter()
 for seed in range(24):
  c=fixture(4+seed%2,8811+seed);z=compile(c);assert check(c,z);a,b,k=count(c,z);truth=0
  F=[p for p in itertools.product(*(range(len(r)) for r in c[0])) if verify(c,p)]
  masks=[[sum(1<<j for j,p in enumerate(F) if v>>p[i]&1) for v in range(f+1)] for i,f in enumerate(dom(c))]
  for d in itertools.product(*(range(1,v+1) for v in dom(c))):
   support=(1<<len(F))-1
   for i,mask in enumerate(d):support&=masks[i][mask]
   v=bool(support);assert accepts(c,z,d)==v;truth+=v
  assert a==truth and a+b==math.prod(dom(c));small.update(models=1,rectangles=a+b,possible=a,impossible=b)
 print('SMALL',dict(small),flush=True)
 out=[]
 for n in (60,250,1000,10000):
  c=fixture(n,9911+n);t=time.perf_counter();z=compile(c);build=(time.perf_counter()-t)*1000;key,comps,T=z
  t=time.perf_counter();assert check(c,z);audit=(time.perf_counter()-t)*1000
  a,b,k=count(c,z,5);full=dom(c);rng=random.Random(n);assert accepts(c,z,full)
  # Each relation query is exact even when counting the whole family exceeds budget.
  d=[tuple(rng.randrange(1,v+1) for v in full) for _ in range(100)];t=time.perf_counter();positive=sum(accepts(c,z,v) for v in d);query=(time.perf_counter()-t)*1000
  # Verify active global constraint: local choices can all be satisfied while aggregate cap fails.
  maxload=sum(max(v for v in tab.values() if v is not None) for tab in T);assert maxload>c[1][key]
  row=dict(n=n,model=fingerprint(c),components=len(comps),max_component=max(map(len,comps)),options=sum(map(len,c[0])),local_rectangles=sum(map(len,T)),global_nonredundant=True,build_ms=round(build,2),audit_ms=round(audit,2),count_complete=a is not None,possible_digits=None if a is None else len(str(a)),impossible_digits=None if b is None else len(str(b)),total_bits=math.prod(full).bit_length(),peak=k,query_ms=round(query,2),query_positive=positive);out.append(row);print(row,flush=True);(P/'r132-factor-results.json').write_text(json.dumps(dict(small=dict(small),rows=out),indent=2))
  (P/f'r132-{n}-factor-proof.json').write_text(json.dumps(dict(model=row['model'],key=key,components=comps,tables=[[ [d,v] for d,v in tab.items()] for tab in T]),separators=(',',':')))
if __name__=='__main__':run()
