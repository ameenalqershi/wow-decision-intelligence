import collections,random,time,itertools,json,math
from pathlib import Path
import numpy as np
from r126_ragged import make,queries,Ragged
from r120_bnb import dom,bits
from r108_diverse import verify
from r113_weighted import check
from r109_global import fingerprint
from r122_bank import make as oldmake
P=Path(__file__).parent
def covers(rule,d):return all(d[i]&v==d[i] for i,v in rule.items())
def resolve(full,rs,pivot):
 # Forbidden union across a pivot; intersection in every other coordinate.
 keys=set().union(*(set(g) for g in rs));out={}
 for i in keys|{pivot}:
  if i==pivot:v=0
  else:v=full[i]
  for g in rs:
   if i==pivot:v|=g.get(i,full[i])
   else:v&=g.get(i,full[i])
  if not v:return None
  if v!=full[i]:out[i]=v
 return out
def replay(c,d,z):
 if z['model']!=fingerprint(c) or tuple(z['domain'])!=tuple(d):return False
 full=dom(c);rules=[]
 try:
  for rec in z['rules']:
   g=dict(rec['group'])
   if len(g)!=len(rec['group']) or any(type(i)!=int or not 0<=i<len(full) or type(v)!=int or not 0<v<full[i] or v&full[i]!=v for i,v in g.items()):return False
   if rec['kind']=='row':
    w={rec['row']:1};dd=[set(bits(g.get(i,v))) for i,v in enumerate(full)]
    if not check(c,dd,w)[0]:return False
   elif rec['kind']=='resolve':
    ids=rec['parents'];p=rec['pivot']
    if not 0<=p<len(full) or len(ids)<2 or any(type(i)!=int or not 0<=i<len(rules) for i in ids):return False
    if resolve(full,[rules[i] for i in ids],p)!=g:return False
   else:return False
   rules.append(g)
  return 0<=z['root']<len(rules) and covers(rules[z['root']],d)
 except (KeyError,TypeError,IndexError,ValueError):return False
class Search:
 def __init__(self,c):
  self.c=c;self.E=Ragged(c);self.A=self.E.A;self.B=self.E.b;self.full=dom(c);self.rules=[];self.groups=[];self.index={};self.cache=[{} for a in self.A];self.hits=0;self.nodes=0;self.resolutions=0
  self.base=np.array([a.min(axis=0) for a in self.A],dtype=np.int64)
 def low(self,i,v):
  a=self.cache[i]
  if v not in a:
   x=self.A[i][bits(v)].min(axis=0)
   if len(a)<128:a[v]=x
   return x
  return a[v]
 def add(self,g,rec):
  k=tuple(sorted(g.items()))
  if k in self.index:return self.index[k]
  self.index[k]=len(self.rules);self.groups.append(g);self.rules.append(dict(group=list(k),**rec));return len(self.rules)-1
 def leaf(self,d,k):
  base=int(self.base[:,k].sum());inc=[int(self.low(i,v)[k]-self.base[i,k]) for i,v in enumerate(d)];g={};s=base
  for i in sorted(range(len(d)),key=lambda i:-inc[i]):
   if s>self.B[k]:break
   if inc[i]<=0:break
   v=int(self.base[i,k])+inc[i];g[i]=sum(1<<j for j,a in enumerate(self.A[i][:,k]) if a>=v);s+=inc[i]
  assert s>self.B[k] and covers(g,d)
  return self.add(g,dict(kind='row',row=k))
 def solve(self,d,nodes=1000,seconds=2):
  t=time.perf_counter();self.nodes=0
  def rec(d,L):
   self.nodes+=1
   if self.nodes>nodes or time.perf_counter()-t>seconds:return None,None
   # use learnt relations before re-evaluating all constraints.
   for k,g in enumerate(self.groups):
    if covers(g,d):self.hits+=1;return k,None
   bad=np.flatnonzero(L>self.B)
   if len(bad):return self.leaf(d,int(bad[0])),None
   ids=[i for i,v in enumerate(d) if v.bit_count()>1]
   if not ids:
    p=[v.bit_length()-1 for v in d];assert verify(self.c,p);return None,p
   # Learn a branch that is guaranteed impossible by a single-row lower bound.
   # When unavailable, split on the row with the smallest normalized slack.
   chosen=None
   for k,g in enumerate(self.groups):
    if any(not d[i]&v for i,v in g.items()):continue
    rem=[i for i,v in g.items() if d[i]&v!=d[i]]
    if len(rem)==1:
     i=rem[0];a=d[i]&g[i]
     if a and a!=d[i]:chosen=(i,a);break
   if chosen is None:
    ranges=[self.A[i][bits(d[i])].max(axis=0)-self.low(i,d[i]) for i in ids];R=sum(ranges,np.zeros_like(self.B))
    active=np.flatnonzero(R>self.B-L)
    if not len(active):
     p=[bits(v)[0] for v in d];assert verify(self.c,p);return None,p
    k=int(active[np.argmin((self.B[active]-L[active]+1)/(R[active]+1))])
    ix=max(range(len(ids)),key=lambda x:(ranges[x][k],-d[ids[x]].bit_count()))
    i=ids[ix];a=sorted(bits(d[i]),key=lambda j:self.A[i][j,k]);s=sum(1<<j for j in a[:len(a)//2]);chosen=i,s
   i,s=chosen;parents=[]
   for v in (s,d[i]^s):
    dd=list(d);dd[i]=v;dd=tuple(dd);q,p=rec(dd,L-self.low(i,d[i])+self.low(i,v))
    if p is not None:return None,p
    if q is None:return None,None
    if covers(self.groups[q],d):return q,None
    parents.append(q)
   g=resolve(self.full,[self.groups[k] for k in parents],i);assert g is not None and covers(g,d)
   self.resolutions+=1;return self.add(g,dict(kind='resolve',pivot=i,parents=parents)),None
  root,p=rec(d,sum((self.low(i,v) for i,v in enumerate(d)),np.zeros_like(self.B)))
  if p is not None:status='possible';e=p
  elif root is not None:status='impossible';e=dict(model=fingerprint(self.c),domain=d,rules=self.rules.copy(),root=root);assert replay(self.c,d,e)
  else:status='unknown';e=None
  return status,e,dict(nodes=self.nodes,rules=len(self.rules),resolutions=self.resolutions,hits=self.hits,ms=round((time.perf_counter()-t)*1000,2))
def fixture(n,seed,bad):
 # Three-way forbidden relations on binary options encode inconsistent parity.
 # Additional variables have heterogeneous alternative counts and random dense resources.
 r=random.Random(seed);rows=[];p=[]
 for i in range(n):
  k=2 if i<3 else r.choice([1,3,5,7]);rows.append([{('r',a):r.randrange(1,9) for a in range(6)} for j in range(k)]);p.append(r.randrange(k))
 cap={('r',a):sum(max(z['r',a] for z in row) for row in rows) for a in range(6)}
 nog=[]
 for t in itertools.product(range(2),repeat=3):
  if sum(t)%2: nog.append(tuple((i,frozenset([j])) for i,j in enumerate(t)))
  if bad and sum(t)%2==0:nog.append(tuple((i,frozenset([j])) for i,j in enumerate(t)))
 return rows,cap,nog
def run():
 stats=collections.Counter();res=[]
 for seed in range(64):
  c,_=make(4+seed%3,5,671+seed,'dense' if seed%2 else 'sparse',True);E=Search(c)
  for d in queries(c,881+seed,4):
   truth=any(verify(c,p) for p in itertools.product(*(bits(v) for v in d)));st,z,s=E.solve(d,2000,2);assert st!='unknown' and (st=='possible')==truth
   if st=='possible':assert verify(c,z) and all(v>>j&1 for v,j in zip(d,z))
   stats[st]+=1
 print('SMALL',dict(stats),flush=True)
 for n in (10,60,250,1000):
  for bad in (True,False):
   c=fixture(n,811+n,bad);E=Search(c)
   # Force branching on actual logical conflict variables by restricting other operations
   # to their full domains; capacities are deliberately slack.
   st,z,s=E.solve(dom(c),300,3);assert st!='unknown' and (st=='impossible')==bad
   if bad:
    import copy
    zz=copy.deepcopy(z);zz['model']='0'*64;assert not replay(c,dom(c),zz)
   row=dict(n=n,bad=bad,status=st,**s);res.append(row);print('FIXTURE',row,flush=True)
 (P/'r126-resolution-results.json').write_text(json.dumps(dict(small=dict(stats),fixtures=res),indent=2))
 out=[]
 for r in json.load(open(P/'r125-lns-results.json')):
  n,m=r['n'],r['resources'];c=oldmake(n,m,791+n,0.0);E=Search(c)
  for e in r['queries']:
   if e['path']!='unknown':continue
   d=tuple(e['domain']);st,z,s=E.solve(d,100,1.2)
   if st=='possible':assert verify(c,z) and all(v>>j&1 for v,j in zip(d,z))
   row=dict(n=n,query=e['query'],status=st,**s);out.append(row);print('RESIDUAL',row,flush=True)
   (P/'r126-resolution-residual.json').write_text(json.dumps(out,indent=2))
if __name__=='__main__':run()
