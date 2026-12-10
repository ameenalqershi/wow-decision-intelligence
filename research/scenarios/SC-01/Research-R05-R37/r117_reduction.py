import numpy as np, random, math, collections, time, json,itertools
from fractions import Fraction as Q
from pathlib import Path
from ortools.linear_solver import pywraplp
from ortools.sat.python import cp_model
P=Path(__file__).parent
def rank_basis(A):
 # Exact rational elimination on rows, retaining original row identities and pivot columns.
 rows=[];piv=[];ids=[]
 for i in range(len(A)):
  v=[Q(int(x)) for x in A[i]]
  for j,b in zip(piv,rows):
   if v[j]:
    c=v[j];v=[x-c*y for x,y in zip(v,b)]
  j=next((j for j,x in enumerate(v) if x),None)
  if j is None:continue
  c=v[j];rows.append([x/c for x in v]);piv.append(j);ids.append(i)
 return ids,piv
def rank_mod(A,p=1000000007):
 # use smaller prime to keep int64 products safe, modular rank is lower bound.
 p=65521;R=A.astype(np.int64)%p;r=0
 for j in range(R.shape[1]):
  ix=np.flatnonzero(R[r:,j])
  if not len(ix):continue
  k=r+int(ix[0]);R[[k,r]]=R[[r,k]];R[r]=(R[r]*pow(int(R[r,j]),-1,p))%p
  f=R[r+1:,j].copy();R[r+1:]=(R[r+1:]-f[:,None]*R[r])%p;r+=1
  if r==len(R):break
 return r
def check(A,b,target,weights,D):
 if type(D)!=int or D<=0 or any(type(k)!=int or type(v)!=int or k==target or not 0<=k<len(b) or v<=0 for k,v in weights.items()):return False
 # Python integers, independently from LP solver.
 return sum(int(b[k])*v for k,v in weights.items())<=int(b[target])*D and all(sum(int(A[k,i])*v for k,v in weights.items())>=int(A[target,i])*D for i in range(A.shape[1]))
def certificate(A,b,target,active):
 ids=[k for k in active if k!=target];n=A.shape[1]
 if not ids:return None
 s=pywraplp.Solver.CreateSolver('GLOP');s.SetTimeLimit(400)
 w=[s.NumVar(0,s.infinity(),'') for k in ids];s.Minimize(sum(int(b[k])*v for k,v in zip(ids,w)))
 # constraint generation, verify on ALL original columns
 cols=set(range(min(n,24)))
 def add(i):s.Add(sum(int(A[k,i])*v for k,v in zip(ids,w))>=int(A[target,i]))
 for i in cols:add(i)
 for _ in range(8):
  if s.Solve()!=s.OPTIMAL:return None
  val=np.array([v.solution_value() for v in w]);delta=A[target]-val@A[ids]
  if delta.max()>1e-7:
   new=[int(i) for i in np.argsort(-delta)[:24] if delta[i]>1e-7 and int(i) not in cols]
   if not new:return None
   for i in new:add(i);cols.add(i)
   continue
  for D in (1000,1000000):
   weights={k:math.ceil(max(0,float(v))*D-1e-7) for k,v in zip(ids,val) if v>1e-10}
   weights={k:v for k,v in weights.items() if v>0}
   if check(A,b,target,weights,D):return weights,D
  return None
 return None
def reduce(A,b):
 active=set(range(len(b)));proof=[]
 # looser dense rows first, but no planted metadata
 for k in sorted(active,key=lambda k:-int(b[k])):
  z=certificate(A,b,k,sorted(active))
  if z is not None:proof.append((k,*z));active.remove(k)
 # replay from original rows, ensuring each dependency still available at its removal
 left=set(range(len(b)))
 for k,w,D in proof:
  assert set(w)<=left-{k} and check(A,b,k,w,D);left.remove(k)
 assert left==active
 return sorted(active),proof
def make(n,m,seed,base=3):
 rng=np.random.default_rng(seed);A=rng.integers(1,25,size=(base,n),dtype=np.int64);b=(A.sum(axis=1)*.28).astype(np.int64)
 W=rng.integers(1,6,size=(m-base,base),dtype=np.int64);C=np.vstack([A,W@A]);d=np.concatenate([b,W@b+np.arange(m-base)+1]);perm=rng.permutation(m)
 return C[perm],d[perm]
def truth(A,b,x):
 return all(sum(int(a[i]) for i in range(len(a)) if x>>i&1)<=int(c) for a,c in zip(A,b))
def run():
 small=0
 for seed in range(80):
  A,b=make(6+seed%4,5+seed%4,771+seed,2+seed%2);ids,piv=rank_basis(A);assert len(ids)==rank_mod(A)
  k,p=reduce(A,b);assert len(k)==2+seed%2
  for x in range(1<<A.shape[1]):assert truth(A,b,x)==truth(A[k],b[k],x)
  small+=1
 print('BRUTE',small,flush=True)
 out=[]
 for n,m in [(100,5),(500,10),(1000,20),(5000,50),(10000,50)]:
  A,b=make(n,m,n+71);t=time.perf_counter();k,p=reduce(A,b);ms=(time.perf_counter()-t)*1000
  assert len(k)==3 and len(p)==m-3
  # full exact rank upper bound from original generated linear combinations via exact basis coordinates;
  # find 3 pivot columns, solve each row on them, check all n columns in integer arithmetic.
  from fractions import Fraction
  ids,piv=rank_basis(A[k]);assert len(ids)==3
  def coords(row):
   M=[[Q(int(A[k[j],i])) for j in range(3)]+[Q(int(row[i]))] for i in piv]
   for j in range(3):
    h=next(h for h in range(j,3) if M[h][j]);M[j],M[h]=M[h],M[j];c=M[j][j];M[j]=[x/c for x in M[j]]
    for h in range(3):
     if h!=j:
      c=M[h][j];M[h]=[x-c*y for x,y in zip(M[h],M[j])]
   return [x[-1] for x in M]
  for a in A:
   c=coords(a);D=math.lcm(*(x.denominator for x in c));w=[int(x*D) for x in c]
   assert all(sum(w[j]*int(A[k[j],i]) for j in range(3))==int(a[i])*D for i in range(n))
  row=dict(n=n,original=m,retained=len(k),rank=3,removed=len(p),density=1.0,ms=round(ms,2),unique_columns=len(set(map(tuple,A.T))))
  out.append(row);print(json.dumps(row),flush=True);(P/'r117-reduction-results.json').write_text(json.dumps(dict(brute=small,rows=out),indent=2))
 # Rank deficiency does not justify deletion: two independent axes, third tighter mixed constraint.
 A=np.array([[1,0],[0,1],[1,1]]);b=np.array([1,1,1]);k,p=reduce(A,b)
 assert len(rank_basis(A)[0])==2 and 2 in k and not truth(A,b,3) and truth(A[:2],b[:2],3)
 print('RANK_COUNTEREXAMPLE',k,flush=True)
if __name__=='__main__':run()
