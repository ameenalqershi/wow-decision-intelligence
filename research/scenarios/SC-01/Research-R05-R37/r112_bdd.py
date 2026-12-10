import collections,itertools,random,time,json,math,sys
from pathlib import Path
P=Path(__file__).parent
class Limit(Exception):pass
class BDD:
 def __init__(self,n,cap=250000,states=400000,seconds=5):
  self.n=n;self.nodes=[None,None];self.unique={};self.cache={};self.cap=cap;self.states=states;self.start=time.perf_counter();self.seconds=seconds
 def guard(self):
  if len(self.nodes)>self.cap or len(self.cache)>self.states or time.perf_counter()-self.start>self.seconds:raise Limit('node_state_time_budget')
 def node(self,i,a,b):
  if a==b:return a
  key=(i,a,b)
  if key not in self.unique:self.guard();self.unique[key]=len(self.nodes);self.nodes.append(key)
  return self.unique[key]
 def top(self,u):return self.n if u<2 else self.nodes[u][0]
 def split(self,u,i):
  return self.nodes[u][1:] if self.top(u)==i else (u,u)
 def op(self,k,u,v):
  if k=='and':
   if not u or not v:return 0
   if u==1:return v
   if v==1 or u==v:return u
  else:
   if u==1 or v==1:return 1
   if not u:return v
   if not v or u==v:return u
  key=(k,min(u,v),max(u,v))
  if key not in self.cache:
   self.guard();i=min(self.top(u),self.top(v));a,b=self.split(u,i);c,d=self.split(v,i);self.cache[key]=self.node(i,self.op(k,a,c),self.op(k,b,d))
  return self.cache[key]
 def neg(self,u):
  if u<2:return 1-u
  k=('not',u)
  if k not in self.cache:
   self.guard();i,a,b=self.nodes[u];self.cache[k]=self.node(i,self.neg(a),self.neg(b))
  return self.cache[k]
 def compile(self,w,cap):
  n=self.n;m=len(cap);suffix=[(0,)*m for _ in range(n+1)]
  for i in range(n-1,-1,-1):suffix[i]=tuple(a+b for a,b in zip(w[i],suffix[i+1]))
  memo={}
  def rec(i,r):
   if min(r)<0:return 0
   if i==n or all(a>=b for a,b in zip(r,suffix[i])):return 1
   r=tuple(min(a,b) for a,b in zip(r,suffix[i]));key=(i,r)
   if key not in memo:
    if len(memo)>=self.states:raise Limit('compile_states')
    self.guard();memo[key]=self.node(i,rec(i+1,r),rec(i+1,tuple(a-b for a,b in zip(r,w[i]))))
   return memo[key]
  root=rec(0,tuple(cap));return root,len(memo)
 def boundary(self,root):
  # Minimal forbidden: F(x)=false and every removal yields F=true.
  # Maximal feasible: F(x)=true and every addition yields F=false.
  # A recursive exact recurrence over cofactors, avoiding n independent formula products.
  memo={}
  def rec(i,u):
   if i==self.n:return (1-u,u)
   if u==0:
    # false constant => only empty suffix minimal; no maximal feasible
    a,b=rec(i+1,0);return self.node(i,a,0),0
   if u==1:
    a,b=rec(i+1,1);return 0,self.node(i,0,b)
   key=(i,u)
   if key not in memo:
    self.guard();a,b=self.split(u,i);ma,xa=rec(i+1,a);mb,xb=rec(i+1,b)
    # x_i=1 requires removal i feasible in low cofactor.
    # x_i=0 maximal requires adding i infeasible in high cofactor.
    memo[key]=(self.node(i,ma,self.op('and',mb,a)),self.node(i,self.op('and',xa,self.neg(b)),xb))
   return memo[key]
  return rec(0,root)
 def count(self,u):
  memo={}
  def rec(u,i):
   if u<2:return u*(1<<(self.n-i))
   key=(u,i)
   if key not in memo:
    j,a,b=self.nodes[u];memo[key]=(1<<(j-i))*(rec(a,j+1)+rec(b,j+1))
   return memo[key]
  return rec(u,0)
 def test(self,u,x):
  while u>=2:
   i,a,b=self.nodes[u];u=b if x>>i&1 else a
  return bool(u)
 def reachable(self,u):
  seen=set();q=[u]
  while q:
   v=q.pop()
   if v<2 or v in seen:continue
   seen.add(v);q.extend(self.nodes[v][1:])
  return len(seen)
def make(n,m,seed,profile):
 r=random.Random(seed);w=[];seen=set()
 while len(w)<n:
  a=tuple(r.randrange(1,11) if profile=='weighted' else r.randrange(0,8) for _ in range(m))
  if not any(a) or a in seen:continue
  seen.add(a);w.append(a)
 b=[int(sum(a[j] for a in w)*(.35+.15*r.random())) for j in range(m)]
 return w,b
def isfeas(w,b,x):
 return all(sum(a[j] for i,a in enumerate(w) if x>>i&1)<=c for j,c in enumerate(b))
def run():
 rng=random.Random(391);cases=0
 for n in (5,8,11):
  for z in range(40):
   w,b=make(n,3,z+331,'weighted');D=BDD(n);f,_=D.compile(w,b);mn,mx=D.boundary(f)
   F={x for x in range(1<<n) if isfeas(w,b,x)}
   M={x for x in range(1<<n) if x not in F and all((x&~(1<<i)) in F for i in range(n) if x>>i&1)}
   X={x for x in F if all((x|1<<i) not in F for i in range(n) if not x>>i&1)}
   for u,s in [(f,F),(mn,M),(mx,X)]:
    assert D.count(u)==len(s) and all(D.test(u,x)==(x in s) for x in range(1<<n))
   cases+=1
 print('BRUTE',cases,flush=True)
 out=[]
 for n,m in [(16,3),(24,3),(32,3),(48,3),(64,4),(100,6),(200,8)]:
  for profile in ('weighted','sparse'):
   w,b=make(n,m,441+n,profile);D=BDD(n,seconds=3);t=time.perf_counter();row=dict(n=n,resources=m,profile=profile,unique=len(set(w)),density=1.0)
   try:
    f,states=D.compile(w,b);row.update(feasible_worlds=str(D.count(f)),compile_states=states,feasible_nodes=D.reachable(f))
    # independent capacity DP for n<=32 (finite residual-state map with forward counts)
    if n<=24:
     dp={(0,)*m:1}
     for a in w:
      q=collections.Counter(dp)
      for z,c in dp.items():
       x=tuple(i+j for i,j in zip(z,a))
       if all(i<=j for i,j in zip(x,b)):q[x]+=c
      dp=q
     assert sum(dp.values())==D.count(f);row['forward_count_checked']=True
    mn,mx=D.boundary(f);row.update(status='complete',minimal=str(D.count(mn)),maximal=str(D.count(mx)),minimal_nodes=D.reachable(mn),maximal_nodes=D.reachable(mx))
    for _ in range(1000):
     x=rng.getrandbits(n);ok=isfeas(w,b,x)
     assert D.test(f,x)==ok
     assert D.test(mn,x)==(not ok and all(isfeas(w,b,x&~(1<<i)) for i in range(n) if x>>i&1))
     assert D.test(mx,x)==(ok and all(not isfeas(w,b,x|1<<i) for i in range(n) if not x>>i&1))
    row['sample_checks']=1000
   except Limit as e:row.update(status='unknown_budget',reason=str(e))
   row.update(total_nodes=len(D.nodes),ms=round((time.perf_counter()-t)*1000,2));out.append(row);print(json.dumps(row),flush=True)
   (P/'r112-bdd-results.json').write_text(json.dumps(dict(brute_cases=cases,rows=out),indent=2))
if __name__=='__main__':run()
