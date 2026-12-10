import collections,itertools,heapq,math,random,time,json,hashlib
from pathlib import Path
import numpy as np
from ortools.sat.python import cp_model
from r108_diverse import gen,PROFILES,verify,brute
from r109_global import fingerprint
P=Path(__file__).parent
def bits(a):return [j for j in range(a.bit_length()) if a>>j&1]
def volume(d):return math.prod(a.bit_count() for a in d)
def dom(c,pred=()):
 d=[(1<<len(r))-1 for r in c[0]]
 for i,a in pred:d[i]&=sum(1<<j for j in a)
 return tuple(d)
class Engine:
 def __init__(self,c):
  self.c=c;rows,cap,nog=c;self.keys=list(cap);ix={k:j for j,k in enumerate(self.keys)}
  self.b=np.array(list(cap.values())+[len(cl)-1 for cl in nog],dtype=np.int64)
  self.A=[np.zeros((len(r),len(self.b)),dtype=np.int64) for r in rows]
  for i,r in enumerate(rows):
   for j,z in enumerate(r):
    for k,v in z.items():self.A[i][j,ix[k]]=v
  for k,cl in enumerate(nog,len(cap)):
   assert len({i for i,a in cl})==len(cl)
   for i,a in cl:
    for j in a:self.A[i][j,k]=1
  assert np.all(self.b>=0) and all(np.all(a>=0) for a in self.A)
  # guard against overflow in aggregate exact integer arithmetic
  assert sum(int(a.max()) for a in self.A)<2**62
  self.cache=[{} for _ in rows]
 def extrema(self,i,d):
  z=self.cache[i]
  if d not in z:
   a=self.A[i][bits(d)];v=(a.min(axis=0),a.max(axis=0))
   if len(z)<64:z[d]=v
   return v
  return z[d]
 def box(self,d):
  lo=np.zeros_like(self.b);hi=lo.copy()
  for i,a in enumerate(d):
   x,y=self.extrema(i,a);lo+=x;hi+=y
  return lo,hi
 def witness(self,d,seconds=.7):
  m=cp_model.CpModel();x=[];inc=collections.defaultdict(list)
  for i,a in enumerate(d):
   z={j:m.new_bool_var('') for j in bits(a)};x.append(z);m.add_exactly_one(z.values())
   for j,v in z.items():
    for k in np.flatnonzero(self.A[i][j]):inc[int(k)].append(int(self.A[i][j,k])*v)
  for k,v in inc.items():m.add(sum(v)<=int(self.b[k]))
  s=cp_model.CpSolver();s.parameters.num_search_workers=1;s.parameters.max_time_in_seconds=seconds;st=s.solve(m)
  if st not in (cp_model.OPTIMAL,cp_model.FEASIBLE):return None
  p=[next(j for j,v in z.items() if s.value(v)) for z in x];assert verify(self.c,p) and all(a>>j&1 for a,j in zip(d,p));return p
 def expand(self,d,p):
  q=[1<<j for j in p];mx=[self.A[i][j].copy() for i,j in enumerate(p)];total=sum(mx,np.zeros_like(self.b))
  # greedy safe rectangle, no claim of maximum-volume rectangle
  for i in sorted(range(len(d)),key=lambda i:-d[i].bit_count()):
   for j in bits(d[i]):
    if q[i]>>j&1:continue
    v=np.maximum(mx[i],self.A[i][j])
    if np.all(total+v-mx[i]<=self.b):total+=v-mx[i];mx[i]=v;q[i]|=1<<j
  return tuple(q)
 def split(self,d,lo,hi,mode):
  ids=[i for i,a in enumerate(d) if a.bit_count()>1]
  if mode=='fixed':
   i=ids[0];return i,1<<bits(d[i])[0]
  # Most constraining active inequality, then select option partition by its contribution.
  active=np.flatnonzero(hi>self.b)
  k=int(active[np.argmin((self.b[active]-lo[active]+1)/(hi[active]-lo[active]+1))])
  i=max(ids,key=lambda i:(int(self.extrema(i,d[i])[1][k]-self.extrema(i,d[i])[0][k]),d[i].bit_count(),-i))
  a=sorted(bits(d[i]),key=lambda j:(self.A[i][j,k],j));return i,sum(1<<j for j in a[:len(a)//2])
 def solve(self,d,mode='adaptive',nodes=500,seconds=3,seedbox=True):
  t=time.perf_counter();tree=[['u']];q=[];L=I=0;serial=0;used=0;T=volume(d)
  if not T:return dict(tree=[['e']],lower=0,upper=0,total=0,nodes=0,ms=0,mode=mode)
  def push(a,node,lo,hi):
   nonlocal serial
   heapq.heappush(q,(-volume(a),serial,a,node,lo,hi));serial+=1
  lo,hi=self.box(d)
  if seedbox and np.all(lo<=self.b) and np.any(hi>self.b):
   p=self.witness(d)
   if p is not None:
    a=self.expand(d,p);tree[0]=['c',list(a),[]];L=volume(a)
    # first difference partition of complement of safe rectangle
    cur=list(d)
    for i,v in enumerate(a):
     if cur[i]==v:continue
     z=cur.copy();z[i]^=v;node=len(tree);tree.append(['u']);tree[0][2].append(node);z=tuple(z)
     x,y=self.box(z);push(z,node,x,y);cur[i]=v
   else:push(d,0,lo,hi)
  else:push(d,0,lo,hi)
  while q and used<nodes and time.perf_counter()-t<seconds:
   neg,_,a,node,lo,hi=heapq.heappop(q);v=-neg;used+=1
   bad=np.flatnonzero(lo>self.b)
   if len(bad):tree[node]=['i',int(bad[0])];I+=v;continue
   if np.all(hi<=self.b):tree[node]=['f'];L+=v;continue
   i,s=self.split(a,lo,hi,mode);oldl,oldh=self.extrema(i,a[i]);child=[]
   for mask in (s,a[i]^s):
    dd=list(a);dd[i]=mask;dd=tuple(dd);newl,newh=self.extrema(i,mask);j=len(tree);tree.append(['u']);child.append(j);push(dd,j,lo-oldl+newl,hi-oldh+newh)
   tree[node]=['s',i,s,*child]
  return dict(tree=tree,lower=L,upper=T-I,total=T,nodes=used,unresolved=len(q),ms=round((time.perf_counter()-t)*1000,2),mode=mode,seedbox=seedbox)
def audit(c,d,res):
 # Rebuild evidence from original sparse resource dictionaries and logical clauses.
 # No calls to Engine, no reliance on search's cached extrema.
 rows,cap,nog=c;keys=list(cap);tree=res['tree'];visited=set();cache={}
 def ranges(i,a):
  k=(i,a)
  if k in cache:return cache[k]
  js=bits(a);z=collections.defaultdict(list)
  for j in js:
   for k,v in rows[i][j].items():z[k].append(v)
  low={k:min(v) for k,v in z.items() if len(v)==len(js)};high={k:max(v) for k,v in z.items()}
  if len(cache)<50000:cache[i,a]=low,high
  return low,high
 def bound(a,upper,k=None):
  if k is not None and k>=len(keys):
   cl=nog[k-len(keys)];return sum(bool(a[i]&sum(1<<j for j in z)) if upper else not bool(a[i]&~sum(1<<j for j in z)) for i,z in cl),len(cl)-1
  if k is not None:
   key=keys[k];return sum((max if upper else min)(rows[i][j].get(key,0) for j in bits(v)) for i,v in enumerate(a)),cap[key]
  s=collections.Counter()
  for i,v in enumerate(a):s.update(ranges(i,v)[int(upper)])
  return all(v<=cap[k] for k,v in s.items()) and all(not all((bool(a[i]&sum(1<<j for j in z)) if upper else not bool(a[i]&~sum(1<<j for j in z))) for i,z in cl) for cl in nog)
 def rec(i,a):
  assert 0<=i<len(tree) and i not in visited;visited.add(i);node=tree[i];v=volume(a);typ=node[0]
  if typ=='e':assert v==0;return 0,0
  assert v>0
  if typ=='u':return 0,v
  if typ=='f':assert bound(a,True);return v,v
  if typ=='i':
   k=node[1];assert type(k)==int and 0<=k<len(keys)+len(nog);x,b=bound(a,False,k);assert x>b;return 0,0
  if typ=='s':
   j,s,l,r=node[1:];assert 0<=j<len(a) and 0<s<a[j] and s&a[j]==s
   aa=list(a);aa[j]=s;L,U=rec(l,tuple(aa));aa[j]=a[j]^s;l2,u2=rec(r,tuple(aa));return L+l2,U+u2
  assert typ=='c';box,child=node[1:];assert len(box)==len(a) and all(0<v and v&z==v for z,v in zip(a,box)) and bound(box,True)
  L=U=volume(box);cur=list(a);ids=[j for j in range(len(a)) if a[j]!=box[j]];assert len(ids)==len(child)
  for j,k in zip(ids,child):
   z=cur.copy();z[j]^=box[j];l,u=rec(k,tuple(z));L+=l;U+=u;cur[j]=box[j]
  return L,U
 try:
  L,U=rec(0,d);return len(visited)==len(tree) and (L,U,volume(d))==(res['lower'],res['upper'],res['total'])
 except (AssertionError,IndexError,TypeError,KeyError,ValueError,RecursionError):return False
def exact(c,d):
 return sum(verify(c,p) for p in itertools.product(*(bits(a) for a in d)))
def result(c,d,a):
 t=time.perf_counter();assert audit(c,d,a);ms=(time.perf_counter()-t)*1000
 return {**{k:v for k,v in a.items() if k!='tree'},'audit_ms':round(ms,2),'proof_nodes':len(a['tree']),'coverage':round((1-(a['upper']-a['lower'])/max(1,a['total']))*100,8)}
def random_dense(n,m,seed,k=4):
 r=np.random.default_rng(seed);A=r.integers(1,20,size=(n,k,m),dtype=np.int64);caps=(A.min(axis=1).sum(axis=0)*.35+A.mean(axis=1).sum(axis=0)*.65).astype(int)
 rows=[[{('quota',j):int(v) for j,v in enumerate(a)} for a in rr] for rr in A];cap={('quota',j):int(v) for j,v in enumerate(caps)};nog=[]
 for i in range(0,n-3,3):nog.append(tuple((j,frozenset([0,1])) for j in range(i,i+4)))
 return rows,cap,nog
def run():
 rng=random.Random(992);small=[];dense=[]
 for k,profile in enumerate(PROFILES):
  for s in range(6):
   c=gen(4+s%2,8100+k*100+s,profile,True,s);pred=[(i,{rng.randrange(len(c[0][i]))}) for i in rng.sample(range(len(c[0])),3)] if s%2 else []
   d=dom(c,pred);truth=exact(c,d);E=Engine(c)
   a=E.solve(d,nodes=3000,seconds=2,seedbox=False);assert a['lower']==a['upper']==truth and audit(c,d,a)
   b=E.solve(d,nodes=8,seconds=1,seedbox=False);assert audit(c,d,b) and b['lower']<=truth<=b['upper']
   if b['tree'][0][0]=='s':
    import copy
    z=copy.deepcopy(b);z['tree'][0][-1]=z['tree'][0][-2];assert not audit(c,d,z)
   small.append(dict(profile=profile,exact=truth,partial=result(c,d,b)))
 print('SMALL',len(small),'partial bounds all verified',flush=True)
 for k,profile in enumerate(PROFILES):
  c=gen(60,9200+k,profile);d=dom(c);E=Engine(c)
  a=E.solve(d,mode='fixed',nodes=250,seconds=2,seedbox=False);b=E.solve(d,nodes=250,seconds=2,seedbox=False);z=E.solve(d,nodes=250,seconds=3,seedbox=True)
  row=dict(profile=profile,n=60,options=sum(map(len,c[0])),fixed=result(c,d,a),adaptive=result(c,d,b),guided=result(c,d,z))
  dense.append(row);print('DENSE',profile,[(k,row[k]['coverage'],row[k]['nodes'],row[k]['lower']>0) for k in ('fixed','adaptive','guided')],flush=True)
  (P/'r120-bnb-results.json').write_text(json.dumps(dict(small=small,dense=dense),indent=2))
  if k in (0,2,6): (P/f'r120-{profile}-proof.json').write_text(json.dumps(dict(model=fingerprint(c),domain=d,result=z),separators=(',',':')))
 for n,m in [(20,10),(60,20),(120,50),(250,100),(1000,200)]:
  c=random_dense(n,m,771+n);d=dom(c);E=Engine(c);z=E.solve(d,nodes=250,seconds=4,seedbox=True);row=dict(profile='random_dense_multichoice',n=n,resources=m,options=4*n,guided=result(c,d,z));dense.append(row);print('RANDOM',n,row['guided']['coverage'],row['guided']['lower']>0,row['guided']['nodes'],flush=True);(P/'r120-bnb-results.json').write_text(json.dumps(dict(small=small,dense=dense),indent=2))
if __name__=='__main__':run()
