import numpy as np,random,itertools,collections,json,time,math
from pathlib import Path
from ortools.sat.python import cp_model
from r108_diverse import verify
from r120_bnb import bits,dom
from r113_weighted import check,cert
from r109_global import fingerprint
P=Path(__file__).parent
def make(n,m,seed,profile,small=False):
 rng=random.Random(seed);sizes=[rng.randint(1,4) if small else rng.choice([1,2,3,5,8,13,21]) for _ in range(n)]
 if not small:sizes[0]=65;sizes[1]=129 if n<10000 else 257
 rows=[];plan=[];loads=collections.Counter()
 for i,k in enumerate(sizes):
  opts=[]
  for j in range(k):
   ids=range(m) if profile=='dense' else rng.sample(range(m),min(m,rng.randint(2,8)))
   opts.append({('r',a):rng.randint(1,25) for a in ids})
  rows.append(opts);p=rng.randrange(k);plan.append(p);loads.update(opts[p])
 caps={('r',a):loads[('r',a)]+(0 if profile=='dense' else max(3,loads[('r',a)]//12)) for a in range(m)}
 nog=[]
 for i in range(0,n-4,5):
  ids=list(range(i,i+5));cl=[]
  for j in ids:
   if sizes[j]==1:a={0}
   else:a=set(rng.sample(range(sizes[j]),max(1,sizes[j]//2)))
   cl.append((j,frozenset(a)))
  if all(plan[j] in a for j,a in cl):
   z=next((k for k,j in enumerate(ids) if sizes[j]>1),None)
   if z is None:continue
   j=ids[z];cl[z]=(j,frozenset({(plan[j]+1)%sizes[j]}))
  nog.append(tuple(cl))
 c=(rows,caps,nog);assert verify(c,plan);return c,plan
def queries(c,seed,count):
 rng=random.Random(seed);full=dom(c);n=len(full)
 for j in range(count):
  d=list(full)
  for i in rng.sample(range(n),max(1,round(n*(.15,.4,.7)[j%3]))):
   a=bits(full[i]);d[i]=sum(1<<v for v in rng.sample(a,max(1,len(a)//(2+j%2))))
  yield tuple(d)
class Ragged:
 def __init__(self,c):
  self.c=c;rows,cap,nog=c;self.keys=list(cap);ix={k:j for j,k in enumerate(cap)};m=len(cap)+len(nog)
  self.b=np.array(list(cap.values())+[len(cl)-1 for cl in nog],dtype=np.int64)
  self.A=[np.zeros((len(r),m),dtype=np.int32) for r in rows]
  for i,r in enumerate(rows):
   for j,z in enumerate(r):
    for k,v in z.items():self.A[i][j,ix[k]]=v
  for k,cl in enumerate(nog,len(cap)):
   for i,a in cl:
    for j in a:self.A[i][j,k]=1
  self.n=len(rows)
 def solve(self,d,seed,steps=1800):
  # Arbitrary-size Python masks; no padding or synthetic choices.
  if any(not a for a in d):return 'empty',None,0
  opts=[np.array(bits(v),dtype=np.int64) for v in d];A=self.A;B=self.b;n=self.n
  low=[a[js].min(axis=0) for a,js in zip(A,opts)];L=sum(low,np.zeros_like(B))
  bad=np.flatnonzero(L>B)
  if len(bad):
   w={int(bad[0]):1};assert check(self.c,[set(bits(v)) for v in d],w)[0];return 'certificate',w,0
  r=np.random.default_rng(seed);free=[i for i,a in enumerate(opts) if len(a)>1]
  p=[int(r.choice(a)) for a in opts];load=sum((a[j] for a,j in zip(A,p)),np.zeros_like(B))
  if not free:return ('witness',p,0) if verify(self.c,p) else ('unknown',None,0)
  width=np.maximum.reduce([a.max(axis=0)-a.min(axis=0) for a in A]);scale=np.maximum(1.,width);w=np.ones(len(B));tab=[np.zeros(len(a),dtype=np.int64) for a in A];best=math.inf;bp=p.copy();last=0
  for t in range(steps):
   if np.all(load<=B):return 'witness',p,t
   near=np.flatnonzero(load+width>B);g=np.maximum(load[near]-B[near],0)/scale[near];v=float(g@g)
   if v<best:best=v;bp=p.copy();last=t
   if t-last>max(40,len(free)):
    p=bp.copy()
    for i in r.choice(free,max(1,len(free)//15),replace=False):p[i]=int(r.choice(opts[i]))
    load=sum((a[j] for a,j in zip(A,p)),np.zeros_like(B));last=t;w[:]=1
    for z in tab:z[:]=0
    near=np.flatnonzero(load+width>B)
   if t%max(5,len(free)//15)==0:w=np.maximum(1,np.minimum(w+.8*(load>B),25)*.99)
   # Random candidate subset keeps work bounded for large n; exact witness replay.
   sample=free if len(free)<=48 else r.choice(free,48,replace=False)
   mv=None;score=math.inf
   for i in sample:
    js=opts[i];z=np.maximum(load[near]-B[near]+A[i][np.ix_(js,near)]-A[i][p[i],near],0)/scale[near]
    cost=(z*z*w[near]).sum(axis=1);raw=(z*z).sum(axis=1);cost[(js==p[i])|((tab[i][js]>t)&(raw>=best))]=np.inf
    j=int(cost.argmin())
    if cost[j]<score:score=float(cost[j]);mv=(i,int(js[j]))
   if mv is None:continue
   i,j=mv;old=p[i];load+=A[i][j]-A[i][old];p[i]=j;tab[i][old]=t+int(r.integers(4,12))
  if np.all(load<=B):return 'witness',p,steps
  return 'unknown',None,steps
def cpw(c,d,seconds=.4):
 rows,cap,nog=c;M=cp_model.CpModel();x={(i,j):M.new_bool_var('') for i,a in enumerate(d) for j in bits(a)};inc=collections.defaultdict(list)
 for i,a in enumerate(d):
  M.add_exactly_one(x[i,j] for j in bits(a))
  for j in bits(a):
   for k,v in rows[i][j].items():inc[k].append(v*x[i,j])
 for k,z in inc.items():M.add(sum(z)<=cap[k])
 for cl in nog:M.add(sum(x[i,j] for i,a in cl for j in bits(d[i]) if j in a)<=len(cl)-1)
 s=cp_model.CpSolver();s.parameters.num_search_workers=1;s.parameters.max_time_in_seconds=seconds;st=s.solve(M)
 if st in (cp_model.OPTIMAL,cp_model.FEASIBLE):
  p=[next(j for j in bits(a) if s.value(x[i,j])) for i,a in enumerate(d)];return 'possible',p
 return ('impossible' if st==cp_model.INFEASIBLE else 'unknown'),None
def run():
 small=collections.Counter()
 for seed in range(48):
  c,_=make(4+seed%3,5,772+seed,'dense' if seed%2 else 'sparse',True);E=Ragged(c)
  for d in queries(c,811+seed,4):
   st,z,_=E.solve(d,seed,80);truth=any(verify(c,p) for p in itertools.product(*(bits(v) for v in d)))
   if st=='witness':assert truth and verify(c,z) and all(a>>j&1 for a,j in zip(d,z))
   if st=='certificate':assert not truth
   small[st]+=1
 print('SMALL',dict(small),flush=True)
 out=[]
 for n,m,profile in [(60,20,'dense'),(250,100,'dense'),(1000,200,'dense'),(1000,200,'sparse')]:
  c,p=make(n,m,1721+n,profile);sizes=list(map(len,c[0]));t=time.perf_counter();E=Ragged(c);prep=(time.perf_counter()-t)*1000;res=collections.Counter();ev=[];t=time.perf_counter()
  for j,d in enumerate(queries(c,7811+n,8 if n<10000 else 3)):
   st,z,k=E.solve(d,441+j,220 if n<=1000 else 150)
   if st=='unknown' and n<=250:
    v,p0=cpw(c,d,.45)
    if p0 is not None:st,z='cp_witness',p0
    elif v=='impossible':
     q=cert(c,[set(bits(a)) for a in d],.3)
     if q:st,z='certificate',q[0]
   if st in ('witness','cp_witness'):assert verify(c,z) and all(a>>v&1 for a,v in zip(d,z))
   elif st=='certificate':assert check(c,[set(bits(a)) for a in d],z)[0]
   res[st]+=1;ev.append(dict(query=j,domain=d,status=st,evidence=z,steps=k))
  row=dict(n=n,resources=m,profile=profile,logical=len(c[2]),options=sum(sizes),min_options=min(sizes),max_options=max(sizes),different_sizes=len(set(sizes)),nonzeros=sum(len(a) for r in c[0] for a in r),results=dict(res),prep_ms=round(prep,2),ms=round((time.perf_counter()-t)*1000,2),model=fingerprint(c));out.append(row);print(json.dumps(row),flush=True);(P/'r126-ragged-results.json').write_text(json.dumps(dict(small=dict(small),rows=out),indent=2));(P/f'r126-ragged-{n}-{profile}-evidence.json').write_text(json.dumps(ev,separators=(',',':')))
if __name__=='__main__':run()
