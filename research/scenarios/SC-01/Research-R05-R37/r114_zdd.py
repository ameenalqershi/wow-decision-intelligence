import json,time,random,itertools,collections,gc
from pathlib import Path
from r112_bdd import BDD,Limit,make,isfeas
P=Path(__file__).parent
class ZDD:
 def __init__(self,D,cap=400000,seconds=5):
  self.D=D;self.n=D.n;self.nodes=[None,None];self.unique={};self.memo={};self.fm={};self.cap=cap;self.deadline=time.perf_counter()+seconds
 def guard(self):
  if len(self.nodes)+len(self.memo)+len(self.fm)>self.cap or time.perf_counter()>self.deadline:raise Limit('zdd_budget')
 def node(self,i,l,h):
  if h==0:return l
  k=(i,l,h)
  if k not in self.unique:self.guard();self.unique[k]=len(self.nodes);self.nodes.append(k)
  return self.unique[k]
 def filter(self,z,b,i,dual):
  # Intersect a ZDD family with a BDD predicate, treating skipped ZDD variables as zero.
  if z==0:return 0
  if b<2:return z if (b==1)^dual else 0
  k=(z,b,i,dual)
  if k in self.fm:return self.fm[k]
  self.guard()
  j,l,h=self.D.nodes[b];a,c=(h,l) if dual else (l,h)
  q=self.nodes[z][0] if z>=2 else self.n
  if j<q:r=self.filter(z,a,j+1,dual)
  elif q<j:
   _,x,y=self.nodes[z];r=self.node(q,self.filter(x,b,q+1,dual),self.filter(y,b,q+1,dual))
  else:
   _,x,y=self.nodes[z];r=self.node(q,self.filter(x,a,q+1,dual),self.filter(y,c,q+1,dual))
  self.fm[k]=r;return r
 def minimal(self,b,dual=False):
  # Minimal false assignments of monotone decreasing predicate F;
  # dual predicate is not F(complement x). Its minimal false sets complement maximal feasible sets.
  if b<2:return 0 if (b==1)^dual else 1
  k=(b,dual)
  if k not in self.memo:
   self.guard();i,a,c=self.D.nodes[b]
   if dual:a,c=c,a
   x=self.minimal(a,dual);y=self.minimal(c,dual)
   self.memo[k]=self.node(i,x,self.filter(y,a,i+1,dual))
  return self.memo[k]
 def count(self,u):
  a={0:0,1:1}
  def rec(v):
   if v not in a:
    i,l,h=self.nodes[v];a[v]=rec(l)+rec(h)
   return a[v]
  return rec(u)
 def contains(self,u,x):
  while u>=2:
   i,l,h=self.nodes[u]
   if x&((1<<i)-1):return False
   if x>>i&1:x^=1<<i;u=h
   else:u=l
  return u==1 and not x
def brute(w,b):
 n=len(w);F={x for x in range(1<<n) if isfeas(w,b,x)}
 M={x for x in range(1<<n) if x not in F and all(x&~(1<<i) in F for i in range(n) if x>>i&1)}
 X={x for x in F if all(x|1<<i not in F for i in range(n) if not x>>i&1)}
 return F,M,X
def run():
 rng=random.Random(877);checks=0
 for n in (5,8,11):
  for j in range(30):
   w,b=make(n,3,771+j,'weighted');D=BDD(n);f,_=D.compile(w,b);Z=ZDD(D);m=Z.minimal(f);x=Z.minimal(f,True);F,M,X=brute(w,b)
   assert Z.count(m)==len(M) and Z.count(x)==len(X)
   for a in range(1<<n):
    assert Z.contains(m,a)==(a in M) and Z.contains(x,((1<<n)-1)^a)==(a in X)
   checks+=1
 print('BRUTE',checks,flush=True)
 out=[]
 for n,dim in [(16,3),(24,3),(32,3),(48,3),(64,4),(100,6),(200,8)]:
  for profile in ('weighted','sparse'):
   w,b=make(n,dim,441+n,profile);modes=['original','sum_desc','tightness_desc'] if n<=64 else ['sum_desc']
   for mode in modes:
    ids=list(range(n))
    if mode=='sum_desc':ids.sort(key=lambda i:-sum(w[i]))
    if mode=='tightness_desc':ids.sort(key=lambda i:-sum(x/max(1,y) for x,y in zip(w[i],b)))
    ww=[w[i] for i in ids];D=BDD(n,cap=300000,states=500000,seconds=3);t=time.perf_counter();row=dict(n=n,resources=dim,profile=profile,mode=mode,unique=len(set(w)))
    try:
     f,states=D.compile(ww,b);row.update(feasible=str(D.count(f)),bdd_nodes=D.reachable(f),states=states)
     Z=ZDD(D,cap=450000,seconds=3);a=Z.minimal(f);z=Z.minimal(f,True);row.update(status='complete',minimal=str(Z.count(a)),maximal=str(Z.count(z)),zdd_nodes=len(Z.nodes))
     # Verify independently using raw coefficients and immediate neighbours.
     for j in range(500):
      x=rng.getrandbits(n);ok=isfeas(ww,b,x)
      assert Z.contains(a,x)==(not ok and all(isfeas(ww,b,x&~(1<<i)) for i in range(n) if x>>i&1))
      assert Z.contains(z,((1<<n)-1)^x)==(ok and all(not isfeas(ww,b,x|1<<i) for i in range(n) if not x>>i&1))
     row['checks']=500
    except Limit as e:row.update(status='unknown',reason=str(e))
    row['ms']=round((time.perf_counter()-t)*1000,2);out.append(row);print(json.dumps(row),flush=True)
    (P/'r114-zdd-results.json').write_text(json.dumps(dict(brute=checks,rows=out),indent=2))
    complete=[a for a in out if a['n']==n and a['profile']==profile and a['status']=='complete']
    assert len({(a['feasible'],a['minimal'],a['maximal']) for a in complete})<=1
    del D;gc.collect()
if __name__=='__main__':run()
