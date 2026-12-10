import random,collections,itertools,math,time,json
from pathlib import Path
from r120_bnb import bits,dom
from r126_sparse import Sparse
from r126_ragged import cpw
from r113_weighted import check
from r108_diverse import verify
from r109_global import fingerprint
P=Path(__file__).parent
def make(n,seed,small=False):
 r=random.Random(seed);H=24 if small else 48;M=3 if small else 20;W=3 if small else 16;K=3 if small else 12
 specs=[];meta=[];base=[];rows=[];edges=[]
 for i in range(n):
  stage=i%3;job=i//3;release=(job*7)%(H-12);st=release+stage*3
  q=r.randint(2,6);optional=stage==2 and job%2==0;split=(i%4==1);mat=r.randrange(K);eligible=r.sample(range(M),r.randint(1,min(M,3)));workers=r.sample(range(W),r.randint(1,min(W,3)))
  spec=dict(q=q,optional=optional,split=split,mat=mat,release=release,deadline=min(H,release+12),machines=eligible,workers=workers)
  def chunk(t,z,m,w):return (t,1 if z<=3 else 2,z,m,w)
  ref=(chunk(st,q,eligible[0],workers[0]),)
  if split:ref=(chunk(st,q//2,eligible[0],workers[0]),chunk(st+1,q-q//2,eligible[-1],workers[-1]))
  # A split may run simultaneously or sequentially, but must conserve quantity.
  opts=[ref]
  count=r.randint(1,4 if small else 9)
  for j in range(count):
   t=max(release,st+r.randint(-2,2));m=r.choice(eligible);w=r.choice(workers)
   if split and r.random()<.6:
    a=r.randint(1,q-1);o=(chunk(t,a,m,w),chunk(t+r.randint(0,1),q-a,r.choice(eligible),r.choice(workers)))
   else:o=(chunk(t,q,m,w),)
   # same machine or worker cannot run two overlapping chunks of the same operation
   if len(o)==2:
    a,b=o
    if max(a[0],b[0])<min(a[0]+a[1],b[0]+b[1]) and (a[3]==b[3] or a[4]==b[4]):continue
   if max(t+d for t,d,z,m,w in o)>spec['deadline']:continue
   if o not in opts:opts.append(o)
  if optional:opts.append(())
  p=len(opts)-1 if optional and job%4==0 else 0
  # no base option exposed as a designated index in solver input
  perm=list(range(len(opts)));r.shuffle(perm);base.append(perm.index(p));opts=[opts[j] for j in perm]
  rr=[]
  for o in opts:
   a=collections.Counter()
   for t,d,z,m,w in o:
    for h in range(t,t+d):a['machine',m,h]+=1;a['worker',w,h]+=1;a['power',h]+=z
    for h in range(t//6,H//6+1):a['stock',mat,h]+=z
    a['budget',0]+=z*(m+1)+d
   rr.append(dict(a))
  specs.append(spec);meta.append(opts);rows.append(rr)
  if stage:edges.append((i-1,i))
 def incompatible(a,b):return bool(b) and (not a or max(t+d for t,d,z,m,w in a)>min(t for t,d,z,m,w in b))
 nog=[]
 for i,j in edges:
  for k,a in enumerate(meta[i]):
   bad=frozenset(h for h,b in enumerate(meta[j]) if incompatible(a,b))
   if bad:nog.append(((i,frozenset([k])),(j,bad)))
 # Five-way shared setup rule: at most 4 of the selected operations may use the specified alternatives together.
 groups=[]
 for i in range(0,n-4,5):
  g=[]
  for j in range(i,i+5):
   v=frozenset(k for k,a in enumerate(meta[j]) if a and a[0][3]==specs[j]['machines'][-1])
   if not v:break
   g.append((j,v))
  if len(g)==5 and not all(base[j] in a for j,a in g):nog.append(tuple(g));groups.append(tuple(g))
 use=collections.Counter()
 for i,j in enumerate(base):use.update(rows[i][j])
 cap={}
 for k in set().union(*(set(o) for rr in rows for o in rr)):
  if k[0] in ('machine','worker'):cap[k]=max(1,use[k]) # pooled parallel units
  else:cap[k]=use[k]+max(2,use[k]//8)
 # stock cumulative availability must be nondecreasing, not arbitrary period caps.
 for a in range(K):
  v=0
  for h in range(H//6+1):
   k=('stock',a,h);v=max(v,cap.get(k,0));cap[k]=v
 cap=dict(sorted(cap.items(),key=lambda x:repr(x[0])))
 c=(rows,cap,nog);data=dict(specs=specs,meta=meta,edges=edges,groups=groups,cap=cap)
 assert physical(data,base) and verify(c,base)
 return c,data,base
def physical(d,p):
 # independent reconstruction of typed production semantics; does not read compiled option rows or nogoods.
 specs,meta,cap=d['specs'],d['meta'],d['cap'];machine=collections.Counter();worker=collections.Counter();power=collections.Counter();stock=collections.Counter();budget=0
 if len(p)!=len(meta) or any(not 0<=j<len(a) for j,a in zip(p,meta)):return False
 chosen=[a[j] for a,j in zip(meta,p)]
 for s,o in zip(specs,chosen):
  if not o:
   if not s['optional']:return False
   continue
  if sum(a[2] for a in o)!=s['q'] or (len(o)>1 and not s['split']):return False
  for t,dur,q,m,w in o:
   if q<=0 or dur<=0 or t<s['release'] or t+dur>s['deadline'] or m not in s['machines'] or w not in s['workers']:return False
   for h in range(t,t+dur):machine[m,h]+=1;worker[w,h]+=1;power[h]+=q
   stock[s['mat'],t//6]+=q;budget+=q*(m+1)+dur
 for i,j in d['edges']:
  a,b=chosen[i],chosen[j]
  if b and (not a or max(t+dur for t,dur,q,m,w in a)>min(t for t,dur,q,m,w in b)):return False
 if any(all(p[i] in a for i,a in g) for g in d['groups']):return False
 for k,v in cap.items():
  f=k[0]
  if f=='machine':u=machine[k[1:]]
  elif f=='worker':u=worker[k[1:]]
  elif f=='power':u=power[k[1]]
  elif f=='stock':u=sum(stock[k[1],h] for h in range(k[2]+1))
  else:u=budget
  if u>v:return False
 return True
def query(c,seed,count):
 r=random.Random(seed);full=dom(c);n=len(full)
 for j in range(count):
  d=list(full)
  for i in r.sample(range(n),max(1,int(n*(.1,.3,.6)[j%3]))):
   a=bits(full[i]);d[i]=sum(1<<v for v in r.sample(a,max(1,len(a)//2)))
  yield tuple(d)
def contract(c,d):
 # Exact local elimination of precedence inside each job. No independent-job assumption for shared resources.
 rows,cap,nog=c;n=len(rows);local=collections.defaultdict(list);cross=[]
 for cl in nog:
  ids={i//3 for i,a in cl}
  if len(ids)==1:local[next(iter(ids))].append(cl)
  else:cross.append(cl)
 rr=[];maps=[]
 for start in range(0,n,3):
  ids=list(range(start,min(n,start+3)));opt=[];mp=[]
  for p in itertools.product(*(bits(d[i]) for i in ids)):
   if any(all(p[i-start] in a for i,a in cl) for cl in local[start//3]):continue
   u=collections.Counter()
   for i,j in zip(ids,p):u.update(rows[i][j])
   # local capacity violation can safely eliminate a tuple (all loads nonnegative).
   if any(v>cap[k] for k,v in u.items()):continue
   opt.append(dict(u));mp.append(p)
  rr.append(opt);maps.append(mp)
 nn=[]
 for cl in cross:
  by=collections.defaultdict(list)
  for i,a in cl:by[i//3].append((i%3,a))
  g=[]
  for k,terms in by.items():
   s=frozenset(j for j,p in enumerate(maps[k]) if all(p[i] in a for i,a in terms))
   if not s:break
   g.append((k,s))
  else:nn.append(tuple(g))
 return (rr,cap,nn),maps
def expand(maps,p):return [v for a,j in zip(maps,p) for v in a[j]]
def run():
 sm=collections.Counter()
 for s in range(48):
  c,data,_=make(3+s%4,321+s,True)
  for d in query(c,821+s,4):
   q,maps=contract(c,d);truth=0
   for p in itertools.product(*(bits(v) for v in d)):
    a=physical(data,p);assert a==verify(c,p);truth+=a
   z=0
   for p in itertools.product(*(range(len(a)) for a in maps)):
    if verify(q,p):assert physical(data,expand(maps,p));z+=1
   assert truth==z;sm['queries']+=1;sm['feasible_worlds']+=truth;sm['possible' if truth else 'impossible']+=1
 print('SMALL',dict(sm),flush=True)
 out=[]
 for n in (60,250,1000,10000):
  c,data,base=make(n,1911+n);t=time.perf_counter();stats=collections.Counter();ev=[]
  # full-domain query plus held-out random domains, no reference plan given to solver.
  ds=[dom(c)]+list(query(c,4911+n,5))
  for j,d in enumerate(ds):
   t0=time.perf_counter();q,maps=contract(c,d);p=None;proof=None
   if any(not a for a in maps):st='local_empty';proof=next(i for i,a in enumerate(maps) if not a)
   else:
    E=Sparse(q);st,z,k=E.solve(dom(q),781+j,900 if n<=1000 else 1800)
    if st=='witness':p=expand(maps,z)
    elif st=='certificate':proof=z
    elif n<=1000:
     ss,z=cpw(q,dom(q),.6)
     if z is not None:p=expand(maps,z);st='cp_witness'
   if p is not None:assert physical(data,p) and verify(c,p) and all(a>>v&1 for a,v in zip(d,p))
   if st=='certificate':assert check(q,[set(range(len(a))) for a in maps],proof)[0]
   if st=='local_empty':
    # independently check all original choices for this job against original local rules/caps
    ids=list(range(3*proof,min(n,3*proof+3)));local=[cl for cl in c[2] if all(i in ids for i,a in cl)]
    for vals in itertools.product(*(bits(d[i]) for i in ids)):
     p0=dict(zip(ids,vals));u=collections.Counter()
     for i,v in p0.items():u.update(c[0][i][v])
     assert any(v>c[1][k] for k,v in u.items()) or any(all(p0[i] in a for i,a in cl) for cl in local)
   stats[st]+=1;ev.append(dict(query=j,status=st,domain=d,witness=p,proof=proof,job_options=sum(map(len,maps)),ms=round((time.perf_counter()-t0)*1000,2)));print('QUERY',n,j,st,ev[-1]['ms'],flush=True)
  row=dict(n=n,options=sum(map(len,c[0])),max_options=max(map(len,c[0])),optional=sum(s['optional'] for s in data['specs']),splittable=sum(s['split'] for s in data['specs']),nonzeros=sum(len(a) for r in c[0] for a in r),capacity_rows=len(c[1]),logical=len(c[2]),precedence=len(data['edges']),rank5=len(data['groups']),results=dict(stats),ms=round((time.perf_counter()-t)*1000,2),model=fingerprint(c))
  out.append(row);print(json.dumps(row),flush=True);(P/'r127-industrial-results.json').write_text(json.dumps(dict(small=dict(sm),rows=out),indent=2));(P/f'r127-{n}-evidence.json').write_text(json.dumps(ev,separators=(',',':')))
if __name__=='__main__':run()
