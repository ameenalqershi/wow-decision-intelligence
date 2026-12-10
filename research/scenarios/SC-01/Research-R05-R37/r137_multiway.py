import numpy as np,collections,itertools,math,time,json,random,heapq
from pathlib import Path
from r126_ragged import make,cpw
from r132_diagram import Diagram
from r120_bnb import dom,bits
from r109_global import fingerprint
from r108_diverse import verify
P=Path(__file__).parent
class Multiway:
 def __init__(self,c,d,block_limit=4096):
  self.c=c;self.d=d;E=Diagram(c);self.B=E.B;self.n=E.n
  # Domain-specific minima and original nonnegative normalized coefficients.
  self.choices=[bits(v) for v in d];A=[a[js] for a,js in zip(E.A,self.choices)]
  base=[a.min(axis=0) for a in A];self.B=self.B-sum(base,np.zeros_like(E.B));A=[a-v for a,v in zip(A,base)]
  # Automatically balance local product sizes; no requirement for sparse constraint graph.
  groups=[];ids=[];prod=1
  for i,a in enumerate(A):
   if ids and prod*len(a)>block_limit:groups.append(ids);ids=[];prod=1
   ids.append(i);prod*=len(a)
  if ids:groups.append(ids)
  self.groups=groups;self.nodes=[];self.roots=[];self.local_sizes=[]
  self.width=np.maximum(1,self.B)
  for ids in groups:
   V=np.zeros((1,len(self.B)),dtype=np.int64);opts=np.zeros((1,0),dtype=np.int16)
   for i in ids:
    V=(V[:,None,:]+A[i][None,:,:]).reshape(-1,len(self.B))
    opts=np.column_stack((np.repeat(opts,len(A[i]),axis=0),np.tile(self.choices[i],len(V)//len(A[i]))))
   # Keep all block assignments (even locally impossible), for exact disjoint volume.
   self.local_sizes.append(len(V))
   def build(ix):
    v=V[ix];lo=v.min(axis=0);hi=v.max(axis=0);u=len(self.nodes);self.nodes.append(None)
    if len(ix)==1:self.nodes[u]=(lo,hi,1,-1,-1,opts[ix[0]].tolist());return u
    k=int(np.argmax((hi-lo)/self.width));ix=ix[np.argsort(v[:,k],kind='stable')];h=len(ix)//2
    a=build(ix[:h]);b=build(ix[h:]);self.nodes[u]=(lo,hi,len(ix),a,b,None);return u
   self.roots.append(build(np.arange(len(V))))
 def solve(self,seconds=2,maxnodes=20000):
  t=time.perf_counter();total=math.prod(self.local_sizes);lo=bad=0;front=[tuple(self.roots)];visited=0;proof=[];witness=None
  while front and visited<maxnodes and time.perf_counter()-t<seconds:
   ids=front.pop();visited+=1;ns=[self.nodes[u] for u in ids];vol=math.prod(a[2] for a in ns)
   L=sum((a[0] for a in ns),np.zeros_like(self.B));H=sum((a[1] for a in ns),np.zeros_like(self.B))
   if np.any(L>self.B):
    bad+=vol;proof.append(('I',ids));continue
   if np.all(H<=self.B):
    lo+=vol;proof.append(('F',ids))
    if witness is None:
     witness=[-1]*self.n
     for g,u in zip(self.groups,ids):
      while self.nodes[u][3]>=0:u=self.nodes[u][3]
      for i,j in zip(g,self.nodes[u][5]):witness[i]=j
     assert verify(self.c,witness)
    continue
   active=H>self.B;g=max((j for j,a in enumerate(ns) if a[3]>=0),key=lambda j:float(((ns[j][1]-ns[j][0])[active]/self.width[active]).sum())*math.log2(ns[j][2]))
   a,b=ns[g][3:5];q=list(ids);q[g]=a;r=list(ids);r[g]=b
   # Prioritize child with smaller normalized mandatory load, to find possible families.
   if float(self.nodes[a][0]@ (1/self.width))<=float(self.nodes[b][0]@(1/self.width)):front.extend([tuple(r),tuple(q)])
   else:front.extend([tuple(q),tuple(r)])
   proof.append(('S',ids,g))
  unknown=sum(math.prod(self.nodes[u][2] for u in ids) for ids in front);assert lo+bad+unknown==total
  return dict(lower=lo,upper=total-bad,total=total,unknown=unknown,visited=visited,groups=len(self.groups),local_sizes=self.local_sizes,ms=round((time.perf_counter()-t)*1000,2),witness=witness,proof=proof,front=front)
 def audit(self,r):
  # Separate scalar checker rebuilds each leaf's loads from original dictionaries,
  # confirms complete local Cartesian partitions, then replays global split proof.
  rows,cap,nog=self.c;keys=list(cap);B=list(cap.values())+[len(cl)-1 for cl in nog];m=len(B)
  # use raw original contributions, no normalized matrix.
  D={}
  def rec(u,g):
   a=self.nodes[u]
   if a[3]<0:
    p=tuple(a[5]);assert all(self.d[i]>>j&1 for i,j in zip(g,p));load=[sum(rows[i][j].get(k,0) for i,j in zip(g,p)) for k in keys]
    p0=dict(zip(g,p));load += [sum(i in p0 and p0[i] in s for i,s in cl) for cl in nog]
    D[u]=(load,load,1);return {p}
   x=rec(a[3],g);y=rec(a[4],g);assert not x&y
   l,h,n=D[a[3]];l2,h2,n2=D[a[4]];D[u]=([min(v,w) for v,w in zip(l,l2)],[max(v,w) for v,w in zip(h,h2)],n+n2);return x|y
  for u,g in zip(self.roots,self.groups):
   q=rec(u,g);assert len(q)==math.prod(self.d[i].bit_count() for i in g)
  assert sorted(i for g in self.groups for i in g)==list(range(self.n))
  live={tuple(self.roots)};F=I=0
  for tag,ids,*other in r['proof']:
   ids=tuple(ids);assert ids in live;live.remove(ids);ns=[D[u] for u in ids];vol=math.prod(a[2] for a in ns)
   if tag=='S':
    g=other[0];a,b=self.nodes[ids[g]][3:5];assert a>=0 and b>=0
    for u in (a,b):
     q=list(ids);q[g]=u;live.add(tuple(q))
   elif tag=='I':
    assert any(sum(a[0][k] for a in ns)>B[k] for k in range(m));I+=vol
   elif tag=='F':
    assert all(sum(a[1][k] for a in ns)<=B[k] for k in range(m));F+=vol
   else:raise AssertionError(tag)
  assert live==set(map(tuple,r['front']));assert (F,r['total']-I)==(r['lower'],r['upper']);return True
def run():
 sm=collections.Counter();out=[]
 for seed in range(36):
  c,_=make(5+seed%3,5,163721+seed,'dense',True);r=random.Random(seed)
  for j in range(3):
   d=tuple(r.randrange(1,v+1) for v in dom(c));E=Multiway(c,d,8);a=E.solve(2);assert E.audit(a)
   v=sum(verify(c,p) for p in itertools.product(*(bits(x) for x in d)));assert a['lower']==a['upper']==v
   sm.update(queries=1,assignments=a['total'],possible=v)
 print('SMALL',dict(sm),flush=True)
 for n,m,seed in [(32,6,8114),(60,15,7114),(60,20,173711),(250,100,173901),(1000,200,174651)]:
  c,_=make(n,m,seed,'dense',n<=60);r=random.Random(seed)
  # Full domain plus increasingly restrictive, independently sampled domains.
  for j,ratio in enumerate((0,.55,.85,.95)):
   if n>=250 and j<2:continue
   d=tuple(1<<r.choice(bits(v)) if r.random()<ratio else v for v in dom(c))
   t=time.perf_counter();E=Multiway(c,d,256 if n<=60 else 16);a=E.solve(1.2,8000)
   # audit all proof partitions independently (can be slower than construction).
   assert E.audit(a)
   if a['witness'] is not None:assert all(v>>k&1 for v,k in zip(d,a['witness']))
   ref,p=cpw(c,d,.4) if n<=250 else ('not_run',None)
   if ref=='impossible':assert a['lower']==0
   if ref=='possible':assert a['upper']>0
   if a['lower']==a['upper'] and ref!='unknown' and ref!='not_run':assert bool(a['lower'])==(ref=='possible')
   row=dict(n=n,m=m,seed=seed,query=j,restriction=ratio,model=fingerprint(c),status='complete_count' if a['unknown']==0 else 'partial',cp=ref,**{k:v for k,v in a.items() if k not in ('proof','front','witness')},elapsed_ms=round((time.perf_counter()-t)*1000,2))
   out.append(row);print(row,flush=True);(P/'r137-multiway-results.json').write_text(json.dumps(dict(small=dict(sm),rows=out),indent=2))
   (P/f'r137-{n}-{seed}-{j}-proof.json').write_text(json.dumps(dict(model=row['model'],domain=d,group_members=E.groups,tree=[[u[2],u[3],u[4],u[5]] for u in E.nodes],roots=E.roots,**a),separators=(',',':')))
if __name__=='__main__':run()
