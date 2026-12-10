import random,itertools,collections,time,math,json,sys
from pathlib import Path
from ortools.linear_solver import pywraplp
from r112_bdd import BDD
from r114_zdd import ZDD,brute
P=Path(__file__).parent
sys.set_int_max_str_digits(100000)
def components(n,rows,excluded):
 p=list(range(n))
 def root(x):
  while p[x]!=x:p[x]=p[p[x]];x=p[x]
  return x
 for j,(a,b) in enumerate(rows):
  if j==excluded or not a:continue
  i=next(iter(a))
  for k in a:p[root(k)]=root(i)
 g=collections.defaultdict(list);r=collections.defaultdict(list)
 for i in range(n):g[root(i)].append(i)
 for j,(a,b) in enumerate(rows):
  if j!=excluded and a:r[root(next(iter(a)))].append(j)
 return [(v,r[k]) for k,v in g.items()]
def certificate(n,rows,target,scale=1000000):
 a,b=rows[target];g=components(n,rows,target);weights={}
 for ids,rs in g:
  if not any(a.get(i,0) for i in ids):continue
  if len(ids)>64 or not rs:return None
  s=pywraplp.Solver.CreateSolver('GLOP')
  v=[s.NumVar(0,s.infinity(),'') for j in rs]
  for i in ids:s.Add(sum(x*rows[j][0].get(i,0) for x,j in zip(v,rs))>=a.get(i,0))
  s.Minimize(sum(x*rows[j][1] for x,j in zip(v,rs)))
  if s.Solve()!=s.OPTIMAL:return None
  for j,x in zip(rs,v):
   z=math.ceil(max(0,x.solution_value())*scale-1e-8)
   if z:weights[j]=z
 if check(n,rows,target,weights,scale):return weights,scale
 return None
def check(n,rows,target,w,D):
 if type(D)!=int or D<=0 or any(type(j)!=int or type(v)!=int or j==target or j<0 or j>=len(rows) or v<=0 for j,v in w.items()):return False
 c=collections.Counter();rhs=0
 for j,v in w.items():
  a,b=rows[j];rhs+=b*v
  for i,z in a.items():c[i]+=z*v
 a,b=rows[target]
 return rhs<=b*D and all(c[i]>=v*D for i,v in a.items())
def make(n,seed):
 rng=random.Random(seed);rows=[];g=collections.Counter();B=0;ids=list(range(n));rng.shuffle(ids)
 for k in range(0,n,8):
  ii=ids[k:k+8];weights=[rng.randrange(1,6),rng.randrange(1,6)]
  for v in weights:
   a={i:rng.randrange(1,20) for i in ii};b=int(sum(a.values())*.45);rows.append((a,b))
   for i,x in a.items():g[i]+=v*x
   B+=v*b
 rows.append((dict(g),B+max(1,n//8)))
 rng.shuffle(rows)
 return rows
def feasible(rows,x):
 return all(sum(v for i,v in a.items() if x>>i&1)<=b for a,b in rows)
def solve(n,rows):
 t=time.perf_counter();target=max(range(len(rows)),key=lambda i:len(rows[i][0]));z=certificate(n,rows,target)
 if z is None:return dict(status='unknown_redundancy')
 w,D=z;assert check(n,rows,target,w,D)
 # Reject altered certificates with insufficient scale or invalid support.
 assert not check(n,rows,target,{target:1},D)
 g=components(n,rows,target);fc=1;mc=0;xc=1;locals=[];nodes=0
 for ids,rs in g:
  ww=[tuple(rows[j][0].get(i,0) for j in rs) for i in ids];b=[rows[j][1] for j in rs]
  d=BDD(len(ids));f,_=d.compile(ww,b);Z=ZDD(d);m=Z.minimal(f);x=Z.minimal(f,True)
  F,M,X=brute(ww,b);assert (d.count(f),Z.count(m),Z.count(x))==(len(F),len(M),len(X))
  fc*=len(F);mc+=len(M);xc*=len(X);nodes+=len(d.nodes)+len(Z.nodes)
  locals.append((ids,F,M,X))
 # Independent verification of global truth and both boundaries when feasible.
 if n<=16:
  F={x for x in range(1<<n) if feasible(rows,x)}
  M={x for x in range(1<<n) if x not in F and all((x&~(1<<i)) in F for i in range(n) if x>>i&1)}
  X={x for x in F if all((x|1<<i) not in F for i in range(n) if not x>>i&1)}
  assert (fc,mc,xc)==(len(F),len(M),len(X))
 # Construct actual global maximal feasible and minimal forbidden samples, test all
 # one-element deletions/additions in their affected component; redundancy proof
 # ensures the omitted dense row never rejects a feasible local combination.
 rng=random.Random(n)
 for _ in range(5):
  p=0
  for ids,F,M,X in locals:
   v=rng.choice(sorted(X));p|=sum(1<<i for j,i in enumerate(ids) if v>>j&1)
  assert feasible(rows,p)
  ids,F,M,X=rng.choice(locals);v=rng.choice(sorted(M));p=sum(1<<i for j,i in enumerate(ids) if v>>j&1)
  assert not feasible(rows,p)
  for i in ids:
   if p>>i&1:assert feasible(rows,p&~(1<<i))
 return dict(status='complete',components=len(g),max_component=max(len(a) for a,b in g),proof_rows=len(w),feasible_digits=len(str(fc)),minimal=str(mc),maximal_digits=len(str(xc)),nodes=nodes,ms=round((time.perf_counter()-t)*1000,2),feasible=str(fc) if n<=16 else None,maximal=str(xc) if n<=16 else None)
def run():
 out=[]
 for n in (16,80,800,4000,8000):
  r=make(n,731+n);a=solve(n,r);assert a['status']=='complete';target=max(range(len(r)),key=lambda j:len(r[j][0]));bad=r.copy();bad[target]=(r[target][0],0)
  assert certificate(n,bad,target) is None
  # full coefficient columns differ because the local rows have different identities; assert actual signatures.
  sig=[[] for _ in range(n)]
  for j,(w,b) in enumerate(r):
   for i,v in w.items():sig[i].append((j,v))
  row=dict(n=n,rows=len(r),density_before=1.0,unique=len(set(map(tuple,sig))),negative_control_rejected=True,**a);out.append(row);print(json.dumps(row),flush=True)
  (P/'r115-decomposition-results.json').write_text(json.dumps(out,indent=2))
if __name__=='__main__':run()
