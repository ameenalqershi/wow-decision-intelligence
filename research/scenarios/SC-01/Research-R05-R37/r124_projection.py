import numpy as np,itertools,collections,random,time,json,math
from pathlib import Path
from r122_bank import Bank,make,queries
from r120_bnb import bits,dom
from r108_diverse import verify
from r123_center import center
from r113_weighted import check,cp
P=Path(__file__).parent
def normalize(A,d,b,w):
 # all arithmetic bounded by input size in these trials; independent replay below uses Python ints
 z=A@w;z=[z[i,bits(v)] for i,v in enumerate(d)];a=[int(x.min()) for x in z]
 return [list(map(int,x-y)) for x,y in zip(z,a)],int(b@w)-sum(a)
def two(E,d,w,v,cap=100000):
 a,B=normalize(E.A,d,E.b,w);b,C=normalize(E.A,d,E.b,v)
 if min(B,C)<0:return False,0
 B=min(B,sum(map(max,a)));C=min(C,sum(map(max,b)))
 if B>C:a,b,B,C=b,a,C,B
 if B>cap:return None,0
 # Exact minimum second consumption at each reachable first consumption.
 INF=C+1;dp=np.full(B+1,INF,dtype=np.int64);dp[0]=0;peak=1
 for x,y in zip(a,b):
  q=np.full_like(dp,INF)
  for u,z in set(zip(x,y)):
   if u<=B:np.minimum(q[u:],dp[:B+1-u]+z,out=q[u:])
  np.minimum(q,INF,out=q);dp=q;peak=max(peak,int(np.count_nonzero(dp<=C)))
  if dp.min()>C:return False,peak
 return bool(dp.min()<=C),peak
def replay(c,d,w,v,cap=100000):
 # independent sparse Pareto DP, from raw canonical dictionaries, no Bank matrix or numpy
 from r121_learn import coefficients
 a,B=coefficients(c,w);b,C=coefficients(c,v);z={0:0}
 for i,s in enumerate(d):
  js=bits(s);x=min(a[i][j] for j in js);y=min(b[i][j] for j in js);B-=x;C-=y
  a[i]=[a[i][j]-x for j in js];b[i]=[b[i][j]-y for j in js]
 if min(B,C)<0:return False
 for x,y in zip(a,b):
  q={}
  for u,r in z.items():
   for p,s in zip(x,y):
    if u+p<=B and r+s<=C:q[u+p]=min(q.get(u+p,C+1),r+s)
  if not q:return False
  z={};best=C+1
  for u,r in sorted(q.items()):
   if r<best:z[u]=r;best=r
  if len(z)>cap:return None
 return bool(z)
def search(E,d,budget=.6):
 t=time.perf_counter();mask=E.allowed(d);raw=np.where(mask[:,:,None],E.A,2**30).min(axis=1);lo=raw.sum(axis=0);hi=np.where(mask[:,:,None],E.A,0).max(axis=1).sum(axis=0)
 order=sorted(range(E.m),key=lambda k:(E.b[k]-lo[k])/max(1,hi[k]-lo[k]))[:12]
 pairs=list(itertools.combinations(order,2));tests=0;peak=0
 for i,j in pairs:
  if time.perf_counter()-t>budget:break
  w=np.zeros(E.m,dtype=np.int64);v=w.copy();w[i]=1;v[j]=1
  ok,p=two(E,d,w,v);tests+=1;peak=max(peak,p)
  if ok is False:
   a={i:1};b={j:1};assert replay(E.c,d,a,b) is False
   return dict(weights=[a,b],tests=tests,peak=peak),tests
 return None,tests
def fixture(n,m,seed,bad):
 # Four alternatives; 2 complementary dense rows enforce equality.
 # All remaining rows are randomly weighted and contain the known reference plan.
 rng=np.random.default_rng(seed);A=rng.integers(1,30,size=(n,4,m),dtype=np.int64)
 a=2*rng.integers(1,20,size=(n,4),dtype=np.int64);base=rng.integers(80,100,size=n)
 A[:,:,0]=a;A[:,:,1]=base[:,None]-a;p=rng.integers(0,4,size=n);b=A[np.arange(n),p].sum(axis=0);b[0]+=int(bad);b[1]-=int(bad);b[2:]+=n*4
 c=([[{('r',k):int(v) for k,v in enumerate(z)} for z in rr] for rr in A],{('r',k):int(v) for k,v in enumerate(b)},[])
 if not bad:assert verify(c,p.tolist())
 return c
def run():
 small=0
 for s in range(100):
  c=make(5+s%3,5,812+s,.0);E=Bank(c);d=next(queries(c,721+s,1));i,j=random.Random(s).sample(range(E.m),2);w=np.eye(E.m,dtype=np.int64)[i];v=np.eye(E.m,dtype=np.int64)[j]
  a,p=two(E,d,w,v);b=replay(c,d,{i:1},{j:1});ref=any(all(sum(int(E.A[k,t,r]) for k,t in enumerate(x))<=E.b[r] for r in (i,j)) for x in itertools.product(*(bits(v) for v in d)))
  assert a==b==ref;small+=1
 print('SMALL',small,flush=True)
 out=[]
 for n,m in [(20,10),(60,20),(120,50),(250,100),(1000,200)]:
  for bad in (False,True):
   c=fixture(n,m,211+n,bad);E=Bank(c);d=dom(c);t=time.perf_counter();w=np.eye(E.m,dtype=np.int64)[0];v=np.eye(E.m,dtype=np.int64)[1];a,p=two(E,d,w,v);b=replay(c,d,{0:1},{1:1});assert a==b== (not bad)
   # single-row relaxations can each be satisfied, complementary rows are jointly necessary.
   assert all(sum(min(int(E.A[i,j,r]) for j in range(4)) for i in range(n))<=E.b[r] for r in (0,1))
   row=dict(n=n,resources=m,contradiction=bad,projection_possible=a,peak=p,ms=round((time.perf_counter()-t)*1000,2));out.append(row);print(json.dumps(row),flush=True);(P/'r124-projection-results.json').write_text(json.dumps(dict(small=small,fixtures=out),indent=2))
 # actual prior residuals, no planted structure and no inference of feasibility from relaxation
 rs=[]
 for r in json.load(open(P/'r123-residual-results.json')):
  n,m=r['n'],r['m'];c=make(n,m,791+n,r['slack']);E=Bank(c)
  if n==20:continue
  for e in r['queries']:
   if e['status']!='unknown':continue
   d=tuple(e['domain']);z,k=search(E,d,.25);rs.append(dict(n=n,query=e['query'],tests=k,proof=z))
  print('RESIDUAL',n,len([a for a in rs if a['n']==n]),sum(a['proof'] is not None for a in rs if a['n']==n),flush=True);(P/'r124-projection-residual.json').write_text(json.dumps(rs,indent=2))
if __name__=='__main__':run()
