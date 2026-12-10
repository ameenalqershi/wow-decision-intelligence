import time,collections,itertools,json,math,random
from pathlib import Path
import numpy as np
from r132_diagram import Diagram,Budget
from r126_ragged import make
from r120_bnb import dom,bits
from r109_global import fingerprint
from r131_discovery import worlds,ref
P=Path(__file__).parent
def reorder(c):
 rows,cap,nog=c;keys=list(cap)
 # Most restrictive resources and high spread per alternative; no planted plan used.
 A=[np.array([[a.get(k,0) for k in keys] for a in r],dtype=np.int64) for r in rows]
 lo=sum((a.min(axis=0) for a in A),np.zeros(len(keys),dtype=np.int64))
 width=sum((a.max(axis=0)-a.min(axis=0) for a in A),np.zeros(len(keys),dtype=np.int64))
 pressure=1/np.maximum(1,np.array(list(cap.values()))-lo)
 p=sorted(range(len(rows)),key=lambda i:(-float((A[i].max(axis=0)-A[i].min(axis=0))@pressure)/max(1,math.log2(len(rows[i]))),i))
 inv={j:i for i,j in enumerate(p)}
 return ([rows[i] for i in p],cap,[tuple((inv[i],a) for i,a in cl) for cl in nog]),p
class PropDiagram(Diagram):
 def __init__(self,c,budget=100000,seconds=5):
  super().__init__(c,budget,seconds)
  self.flat=np.concatenate(self.A,axis=0);self.off=np.cumsum([0]+list(map(len,self.A)));self.owner=np.repeat(np.arange(self.n),list(map(len,self.A)));self.eliminations=0;self.pruned=0
 def filter(self,i,b):
  off=self.off[i];A=self.flat[off:];starts=self.off[i:-1]-off;own=self.owner[off:]-i;ok=np.ones(len(A),dtype=bool)
  for k in range(len(A)+1):
   mn=np.minimum.reduceat(np.where(ok[:,None],A,10**12),starts,axis=0)
   L=mn.sum(axis=0)
   if np.any(L>b):return None
   nextok=ok&np.all(A-mn[own]<=b-L,axis=1)
   if np.array_equal(ok,nextok):return ok
   self.eliminations+=int(np.count_nonzero(ok&~nextok));ok=nextok
  raise AssertionError('nonconvergence')
 def compile(self):
  def rec(i,b):
   if np.any(b<0):return 0
   if i==self.n:return 1
   if np.all(b>=self.maxs[i]):return self.free[i]
   b=np.minimum(b,self.maxs[i]);k=(i,b.tobytes())
   if k in self.cache:return self.cache[k]
   self.visits+=1
   if self.visits>self.budget or time.perf_counter()>self.deadline:raise Budget('state_or_time')
   ok=self.filter(i,b)
   if ok is None:self.pruned+=1;self.cache[k]=0;return 0
   children=tuple(rec(i+1,b-a) if ok[j] else 0 for j,a in enumerate(self.A[i]))
   z=self.intern(i,children);self.cache[k]=z;return z
  self.root=rec(0,self.B);return self.root
def replay(c,proof,seconds=12):
 # Separate scalar raw-row implementation, with domain pruning by mandatory load.
 t=time.perf_counter();rows,cap,nog=c;keys=list(cap);B=tuple(cap.values())+tuple(len(cl)-1 for cl in nog);n=len(rows);m=len(B);A=[]
 for i,r in enumerate(rows):
  A.append([tuple(o.get(k,0) for k in keys)+tuple(int(any(h==i and j in s for h,s in cl)) for cl in nog) for j,o in enumerate(r)])
 mn=[tuple(min(a[k] for a in r) for k in range(m)) for r in A]
 B=tuple(b-sum(a[k] for a in mn) for k,b in enumerate(B))
 A=[[tuple(v-w for v,w in zip(a,mn[i])) for a in r] for i,r in enumerate(A)]
 mx=[(0,)*m for _ in range(n+1)]
 for i in range(n-1,-1,-1):mx[i]=tuple(v+max(a[k] for a in A[i]) for k,v in enumerate(mx[i+1]))
 nodes={u:(i,ch) for u,i,ch in proof['nodes']};seen=set();free=set()
 def alltrue(i,u):
  if i==n:return u==1
  if (i,u) in free:return True
  if u not in nodes:return False
  h,ch=nodes[u]
  if h!=i or len(ch)!=len(A[i]):return False
  if not all(alltrue(i+1,v) for v in set(ch)):return False
  free.add((i,u));return True
 def propagate(i,b):
  ds=[list(r) for r in A[i:]];first=list(range(len(ds[0])))
  while True:
   if any(not r for r in ds):return None
   mins=[tuple(min(v[k] for v in r) for k in range(m)) for r in ds]
   L=tuple(sum(v[k] for v in mins) for k in range(m))
   if any(v>w for v,w in zip(L,b)):return None
   slack=tuple(v-w for v,w in zip(b,L));changed=False
   for h,r in enumerate(ds):
    keep=[j for j,v in enumerate(r) if all(a-z<=s for a,z,s in zip(v,mins[h],slack))]
    if len(keep)!=len(r):
     changed=True;ds[h]=[r[j] for j in keep]
     if h==0:first=[first[j] for j in keep]
   if not changed:return set(first)
 def rec(i,b,u):
  if time.perf_counter()-t>seconds:raise Budget('audit_time')
  if min(b,default=0)<0:return u==0
  if i==n:return u==1
  if all(v>=w for v,w in zip(b,mx[i])):return alltrue(i,u)
  b=tuple(min(v,w) for v,w in zip(b,mx[i]));k=(i,b,u)
  if k in seen:return True
  ok=propagate(i,b)
  if ok is None:return u==0
  if u==0:ch=[0]*len(A[i])
  else:
   if u not in nodes:return False
   h,ch=nodes[u]
   if h!=i or len(ch)!=len(A[i]):return False
  for j,(a,v) in enumerate(zip(A[i],ch)):
   if j not in ok:
    if v!=0:return False
   elif not rec(i+1,tuple(x-y for x,y in zip(b,a)),v):return False
  seen.add(k);return True
 return rec(0,B,proof['root']),len(seen)
def run():
 small=collections.Counter();out=[]
 for s in range(48):
  c,_=make(4+s%3,5,41121+s,'dense',True);z,p=reorder(c);E=PropDiagram(z);E.compile();F=worlds(c);assert E.count()==len(F);a,b,k=E.relation_count();_,total,bad=ref(c,F);assert (a,b)==(total-bad,bad);assert replay(z,E.export())[0]
  small.update(models=1,rectangles=total,possible=a,impossible=b)
 print('SMALL',dict(small),flush=True)
 for n,seed,m in [(8,7111,5),(12,7112,5),(20,7113,15),(24,8113,6),(32,8114,6),(60,7114,15)]:
  c,_=make(n,m,seed,'dense',True);z,p=reorder(c);t=time.perf_counter();E=PropDiagram(z,100000,6);row=dict(n=n,seed=seed,m=m,model=fingerprint(c))
  try:
   E.compile();proof=E.export();row.update(status='compiled',nodes=len(proof['nodes']),assignments=str(E.count()))
   try:
    ok,k=replay(z,proof,10);assert ok;row.update(status='complete_assignments',audit_states=k)
    try:
     a,b,k=E.relation_count(seconds=5);row.update(status='complete_relations',possible=str(a),impossible=str(b),projection_states=k)
    except Budget as e:row['projection_limit']=str(e)
   except Budget as e:row['audit_limit']=str(e)
   (P/f'r135-{n}-diagram.json').write_text(json.dumps(dict(model=row['model'],order=p,**proof),separators=(',',':')))
  except Budget as e:row.update(status='unknown',reason=str(e))
  row.update(states=E.visits,propagation_eliminations=E.eliminations,pruned=E.pruned,ms=round((time.perf_counter()-t)*1000,2));out.append(row);print(row,flush=True);(P/'r135-results.json').write_text(json.dumps(dict(small=dict(small),rows=out),indent=2))
if __name__=='__main__':run()
