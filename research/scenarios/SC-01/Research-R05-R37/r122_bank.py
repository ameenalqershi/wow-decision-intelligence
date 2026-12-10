import numpy as np, collections,random,time,json,itertools,math
from pathlib import Path
from r120_propagation import canonical
from r120_bnb import dom,bits
from r113_weighted import check,cp
from r108_diverse import verify,gen,PROFILES
from r117_reduction import rank_mod
P=Path(__file__).parent
def make(n,m,seed,slack):
 r=np.random.default_rng(seed);A=r.integers(1,25,size=(n,4,m),dtype=np.int64)
 p=r.integers(0,4,size=n);b=A[np.arange(n),p].sum(axis=0)+np.floor(n*slack).astype(int)
 rows=[[{('resource',j):int(v) for j,v in enumerate(z)} for z in a] for a in A]
 # Add genuinely higher-order forbidden combinations, all compatible with the hidden plan.
 nog=[]
 for i in range(0,n-4,4):
  ids=list(range(i,i+5));a=[]
  for j in ids:
   v=int(r.integers(0,4));a.append((j,frozenset([v,(v+1)%4])))
  if all(p[j] in v for j,v in a):a[0]=(ids[0],frozenset([int((p[ids[0]]+1)%4)]))
  nog.append(tuple(a))
 c=canonical((rows,{('resource',j):int(v) for j,v in enumerate(b)},nog));assert verify(c,list(map(int,p)))
 return c
class Bank:
 def __init__(self,c):
  self.c=c;self.n=len(c[0]);self.k=max(map(len,c[0]));self.m=len(c[1])+len(c[2]);self.b=np.array(list(c[1].values())+[len(z)-1 for z in c[2]],dtype=np.int64);keys={k:j for j,k in enumerate(c[1])}
  self.A=np.zeros((self.n,self.k,self.m),dtype=np.int64)
  for i,r in enumerate(c[0]):
   for j,z in enumerate(r):
    for k,v in z.items():self.A[i,j,keys[k]]=v
  for k,cl in enumerate(c[2],len(keys)):
   for i,a in cl:
    for j in a:self.A[i,j,k]=1
  self.weights=[];self.scores=[];self.ids=set()
 def allowed(self,d):return (np.array(d,dtype=np.int64)[:,None]>>np.arange(self.k))&1!=0
 def evaluate(self,mask,w):
  cost=self.A@w;cost=np.where(mask,cost,2**60);return int(cost.min(axis=1).sum()-self.b@w)
 def add(self,w):
  g=math.gcd(*map(int,w))
  if not g:return False
  w=w//g;key=tuple(w)
  if key in self.ids:return False
  self.ids.add(key);self.weights.append(w);self.scores.append((self.A@w,int(self.b@w)));return True
 def proof(self,d,w):
  q={i:int(v) for i,v in enumerate(w) if v};assert check(self.c,[set(bits(v)) for v in d],q)[0];return q
 def single(self,mask):
  lo=np.where(mask[:,:,None],self.A,2**30).min(axis=1).sum(axis=0);gap=lo-self.b
  if gap.max()>0:
   w=np.zeros(self.m,dtype=np.int64);w[gap.argmax()]=1;return w
 def cached(self,mask):
  for i,(z,b) in enumerate(self.scores):
   if np.where(mask,z,2**60).min(axis=1).sum()>b:return self.weights[i]
 def optimize(self,mask,steps=70):
  # Concave separation objective over normalized nonnegative weights.
  # Floating-point search is only a candidate generator; exact integer replay is authoritative.
  A=self.A;B=self.b;scale=np.maximum(1,B);F=A/scale;C=B/scale
  w=np.ones(self.m)/self.m;acc=np.zeros(self.m);rng=np.arange(self.n)
  for t in range(steps):
   score=np.where(mask,F@w,np.inf);j=score.argmin(axis=1);g=F[rng,j].sum(axis=0)-C
   acc+=g;v=w if t%2 else (w+np.maximum(acc,0)/(max(1e-12,np.maximum(acc,0).sum())))/2
   q=np.rint(v/scale*100000000).astype(np.int64)
   if q.any() and self.evaluate(mask,q)>0:return q
   # Exponentiated gradient, all rows remain available.
   z=np.log(np.maximum(w,1e-50))+3*g/np.sqrt(1+t/10);z-=z.max();w=np.exp(z);w/=w.sum()
  return None
def queries(c,seed,count):
 r=random.Random(seed);full=dom(c);n=len(full)
 for j in range(count):
  fraction=(.15,.35,.60,.85)[j%4];k=max(1,round(n*fraction));d=list(full)
  for i in r.sample(range(n),k):
   a=bits(full[i]);v=r.sample(a,r.choice((1,1,2,2,3)) if len(a)>=3 else 1);d[i]=sum(1<<x for x in v)
  yield tuple(d)
def campaign(c,seed,train,test,steps,ref):
 E=Bank(c);t=time.perf_counter();trained=collections.Counter()
 for d in queries(c,seed,train):
  a=E.allowed(d);w=E.single(a)
  if w is not None:trained['single']+=1;continue
  w=E.optimize(a,steps)
  if w is not None:E.proof(d,w);E.add(w);trained['combined']+=1
 trainms=(time.perf_counter()-t)*1000;counts=collections.Counter();byrank=collections.defaultdict(collections.Counter);tm=collections.Counter();refs=collections.Counter();evidence=[]
 for j,d in enumerate(queries(c,seed+100000,test)):
  a=E.allowed(d);t=time.perf_counter();w=E.single(a);tm['single']+=(time.perf_counter()-t)*1000;path='single'
  if w is None:
   t=time.perf_counter();w=E.cached(a);tm['cached']+=(time.perf_counter()-t)*1000;path='bank'
  if w is None:
   t=time.perf_counter();w=E.optimize(a,steps);tm['adaptive']+=(time.perf_counter()-t)*1000;path='adaptive'
  if w is None:path='unknown'
  else:
   proof=E.proof(d,w);evidence.append(dict(query=j,domain=d,weights=list(proof.items())))
  counts[path]+=1;byrank[str(j%4)][path]+=1
  if ref=='brute':
   truth=any(verify(c,p) for p in itertools.product(*(bits(v) for v in d)));st='possible' if truth else 'impossible'
  elif ref=='cp':st=cp(c,[set(bits(v)) for v in d],.4)
  else:st='not_run'
  refs[st]+=1
  if w is not None:assert st!='possible'
  if st=='impossible':refs['certified_infeasible']+=w is not None
 return dict(train=train,test=test,trained=dict(trained),bank_size=len(E.weights),results=dict(counts),reference=dict(refs),by_fraction={k:dict(v) for k,v in byrank.items()},train_ms=round(trainms,2),query_ms={k:round(v,2) for k,v in tm.items()}),evidence
def run():
 small=[];out=[]
 for s in range(40):
  c=make(6+s%2,5,111+s,.05);row,_=campaign(c,991+s,8,8,50,'brute');small.append(row)
 print('SMALL',len(small),sum(r['test'] for r in small),dict(sum((collections.Counter(r['results']) for r in small),collections.Counter())),flush=True)
 for n,m in [(20,10),(60,20),(120,50),(250,100),(1000,200)]:
  for slack in (.0,.7):
   c=make(n,m,791+n,slack);row,e=campaign(c,721+n,24 if n<=250 else 12,40 if n<=250 else 20,65 if n<=250 else 35,'cp' if n<=120 else 'none')
   row.update(n=n,resources=m,slack=slack,density=1.,options=n*4,logical=len(c[2]))
   out.append(row);print(json.dumps(row),flush=True);(P/'r122-bank-results.json').write_text(json.dumps(dict(small=small,rows=out),indent=2));(P/f'r122-bank-{n}-{slack}-evidence.json').write_text(json.dumps(e,separators=(',',':')))
if __name__=='__main__':run()
