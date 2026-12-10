import random,itertools,collections,json,time,math
from pathlib import Path
import numpy as np
from r126_ragged import make,Ragged
from r120_bnb import dom,bits
from r108_diverse import verify
from r109_global import fingerprint
from r131_discovery import worlds,ref
P=Path(__file__).parent
class Budget(Exception):pass
class Diagram:
 # Nodes 0=false,1=true. Every other node consumes exactly one operation.
 # A complete diagram encodes all feasible assignments and their arbitrary domain projections.
 def __init__(self,c,budget=100000,seconds=4):
  self.c=c;E=Ragged(c);self.n=E.n;self.full=dom(c);self.budget=budget;self.deadline=time.perf_counter()+seconds
  # Subtract mandatory minima and saturate residual capacities by remaining maximum load.
  self.A=[a.astype(np.int64)-a.min(axis=0) for a in E.A]
  self.B=E.b-sum((a.min(axis=0).astype(np.int64) for a in E.A),np.zeros_like(E.b))
  self.maxs=[None]*(self.n+1);self.maxs[-1]=np.zeros_like(E.b)
  for i in range(self.n-1,-1,-1):self.maxs[i]=self.maxs[i+1]+self.A[i].max(axis=0)
  self.nodes=[None,None];self.cache={};self.unique={};self.visits=0
  self.free=[1]*(self.n+1)
  for i in range(self.n-1,-1,-1):self.free[i]=self.intern(i,(self.free[i+1],)*len(self.A[i]))
  self.root=None
 def intern(self,i,children):
  if not any(children):return 0
  k=(i,children)
  if k not in self.unique:self.unique[k]=len(self.nodes);self.nodes.append(k)
  return self.unique[k]
 def compile(self):
  def rec(i,b):
   if np.any(b<0):return 0
   if i==self.n:return 1
   if np.all(b>=self.maxs[i]):return self.free[i]
   b=np.minimum(b,self.maxs[i]);k=(i,b.tobytes())
   if k in self.cache:return self.cache[k]
   self.visits+=1
   if self.visits>self.budget or time.perf_counter()>self.deadline:raise Budget('state_or_time')
   children=tuple(rec(i+1,b-a) for a in self.A[i]);z=self.intern(i,children);self.cache[k]=z;return z
  self.root=rec(0,self.B);return self.root
 def count(self):
  memo={0:0,1:1}
  def f(u):
   if u not in memo:memo[u]=sum(f(v) for v in self.nodes[u][1])
   return memo[u]
  return f(self.root)
 def accepts(self,d):
  frontier={self.root}
  for i,v in enumerate(d):
   frontier={self.nodes[u][1][j] for u in frontier if u>1 for j in bits(v)}-{0}
   if not frontier:return False
  return 1 in frontier
 def relation_count(self,budget=150000,seconds=4):
  # Determinize over arbitrary nonempty option subsets, not just singleton assignments.
  # Each subset is one input symbol; equivalent transitions are counted once with multiplicity.
  t=time.perf_counter();cache={};calls=0;tail=[1]*(self.n+1)
  for i in range(self.n-1,-1,-1):tail[i]=tail[i+1]*self.full[i]
  def f(i,S):
   nonlocal calls
   if not S:return 0
   if i==self.n:return int(1 in S)
   if self.free[i] in S:return tail[i]
   k=(i,S)
   if k in cache:return cache[k]
   calls+=1
   if calls>budget or time.perf_counter()-t>seconds or self.full[i]>65535:raise Budget('projection_budget')
   nxt=[frozenset(self.nodes[u][1][j] for u in S)-{0} for j in range(len(self.A[i]))]
   z=[frozenset()];groups=collections.Counter()
   for a in nxt:z+= [s|a for s in z]
   groups.update(z[1:]);ans=sum(mult*f(i+1,u) for u,mult in groups.items());cache[k]=ans;return ans
  x=f(0,frozenset([self.root])-{0});return x,tail[0]-x,calls
 def export(self):
  seen=set();stack=[self.root]
  while stack:
   u=stack.pop()
   if u<2 or u in seen:continue
   seen.add(u);stack.extend(self.nodes[u][1])
  return dict(root=self.root,nodes=[[u,self.nodes[u][0],self.nodes[u][1]] for u in sorted(seen)])
def independent(c,d,proof):
 # Check compressed diagram from raw rows by matching all reachable residual states.
 # The checker has separate raw integer reconstruction, no numpy/compiler state.
 rows,cap,nog=c;keys=list(cap);ix={k:i for i,k in enumerate(keys)};B=list(cap.values())+[len(z)-1 for z in nog];A=[]
 for i,r in enumerate(rows):
  a=[]
  for j,z in enumerate(r):
   q=[0]*len(B)
   for k,v in z.items():q[ix[k]]=v
   for k,cl in enumerate(nog,len(keys)):q[k]=int(any(i==h and j in s for h,s in cl))
   a.append(q)
  A.append(a)
 n=len(rows);mn=[[min(z[k] for z in a) for k in range(len(B))] for a in A];B=tuple(b-sum(v[k] for v in mn) for k,b in enumerate(B))
 A=[[[v-w for v,w in zip(z,m)] for z in a] for a,m in zip(A,mn)];mx=[[0]*len(B) for _ in range(n+1)]
 for i in range(n-1,-1,-1):mx[i]=[v+max(z[k] for z in A[i]) for k,v in enumerate(mx[i+1])]
 nodes={u:(i,ch) for u,i,ch in proof['nodes']};seen=set();free=set()
 def alltrue(i,u):
  if i==n:return u==1
  if (i,u) in free:return True
  if u not in nodes:return False
  h,ch=nodes[u]
  if h!=i or len(ch)!=len(A[i]):return False
  if not all(alltrue(i+1,v) for v in set(ch)):return False
  free.add((i,u));return True
 def rec(i,b,u):
  if min(b,default=0)<0:return u==0
  if i==n:return u==1
  if all(v>=w for v,w in zip(b,mx[i])):return alltrue(i,u)
  b=tuple(min(v,w) for v,w in zip(b,mx[i]));k=(i,b,u)
  if k in seen:return True
  if u==0:ch=[0]*len(A[i])
  else:
   if u not in nodes:return False
   h,ch=nodes[u]
   if h!=i or len(ch)!=len(A[i]):return False
  if not all(rec(i+1,tuple(v-w for v,w in zip(b,a)),j) for a,j in zip(A[i],ch)):return False
  seen.add(k);return True
 return rec(0,B,proof['root']),len(seen)
def run():
 out=[];small=collections.Counter()
 for s in range(36):
  c,_=make(4+s%2,5,6911+s,'dense',True);E=Diagram(c);E.compile();F=worlds(c);assert E.count()==len(F)
  a,b,k=E.relation_count();_,total,bad=ref(c,F);assert (a,b)==(total-bad,bad)
  ok,n=independent(c,dom(c),E.export());assert ok
  small.update(models=1,rectangles=total,possible=a,impossible=b,assignments=len(F),states=n)
 print('SMALL',dict(small),flush=True)
 for n,seed,m in [(8,7111,5),(12,7112,5),(20,7113,15),(24,8113,6),(32,8114,6),(60,7114,15)]:
  c,_=make(n,m,seed,'dense',True);t=time.perf_counter();E=Diagram(c,100000,3);row=dict(n=n,seed=seed,m=m,model=fingerprint(c))
  try:
   E.compile();proof=E.export();ok,k=independent(c,dom(c),proof);assert ok
   row.update(status='complete_assignments',nodes=len(proof['nodes']),assignments=str(E.count()),checker_states=k)
   try:
    a,b,k=E.relation_count(seconds=3);row.update(status='complete_relations',possible=str(a),impossible=str(b),projection_states=k)
   except Budget as e:row['projection_limit']=str(e)
   (P/f'r132-{n}-diagram.json').write_text(json.dumps(dict(model=row['model'],**proof),separators=(',',':')))
  except Budget as e:row.update(status='unknown',reason=str(e))
  row.update(states=E.visits,ms=round((time.perf_counter()-t)*1000,2));out.append(row);print(row,flush=True);(P/'r132-diagram-results.json').write_text(json.dumps(dict(small=dict(small),rows=out),indent=2))
if __name__=='__main__':run()
