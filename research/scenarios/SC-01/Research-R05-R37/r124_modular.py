import numpy as np, collections,itertools,random,time,json
from pathlib import Path
from r122_bank import Bank,make
from r120_bnb import dom,bits
from r108_diverse import verify
from r123_repair import lp
from r117_reduction import rank_mod
P=Path(__file__).parent
def equality_pairs(E,d):
 # For each row, subtract contribution of a reference allowed alternative per operation.
 # Complementary differences imply a constant sum of the two original rows.
 A=E.A;refs=np.array([bits(v)[0] for v in d]);baseline=A[np.arange(E.n),refs];res=A-baseline[:,None,:]
 allowed=E.allowed(d);D=res[allowed].T.copy();rhs=E.b-baseline.sum(axis=0)
 ix=collections.defaultdict(list);pairs=[]
 for j,a in enumerate(D):
  for k in ix.get((-a).tobytes(),[]):
   if rhs[j]+rhs[k]==0 and np.any(a):pairs.append((k,j))
  ix[a.tobytes()].append(j)
 return pairs,D,rhs
def eliminate(D,b,p):
 R=np.column_stack((D%p,b%p)).astype(np.int64);m,n=D.shape;T=np.eye(m,dtype=np.int64);rank=0
 for j in range(n):
  nz=np.flatnonzero(R[rank:,j])
  if not len(nz):continue
  k=rank+int(nz[0]);R[[k,rank]]=R[[rank,k]];T[[k,rank]]=T[[rank,k]]
  v=pow(int(R[rank,j]),-1,p);R[rank]=R[rank]*v%p;T[rank]=T[rank]*v%p
  f=R[:,j].copy();f[rank]=0;nz=np.flatnonzero(f)
  if len(nz):
   R[nz]=(R[nz]-f[nz,None]*R[rank])%p;T[nz]=(T[nz]-f[nz,None]*T[rank])%p
  rank+=1
  if rank==m:break
 bad=np.flatnonzero(np.all(R[:,:n]==0,axis=1)&(R[:,n]!=0))
 return None if not len(bad) else list(map(int,T[bad[0]]))
def discover(E,d):
 pairs,D,b=equality_pairs(E,d)
 if not pairs:return None,0
 for p in (2,3,5,7):
  ids=[i for i,j in pairs];a=eliminate(D[ids],b[ids],p)
  if a is not None:return dict(prime=p,terms=[(i,j,v) for (i,j),v in zip(pairs,a) if v]),len(pairs)
 return None,len(pairs)
def replay(c,d,z):
 # From original resource coefficients, not the dense matrix or elimination code.
 rows,cap,nog=c;keys=list(cap);p=z['prime'];terms=z['terms']
 if p not in (2,3,5,7) or not terms:return False
 def coef(i,j,k):
  if k<len(keys):return rows[i][j].get(keys[k],0)
  return int(any(i==ii and j in a for ii,a in nog[k-len(keys)]))
 def rhs(k):return cap[keys[k]] if k<len(keys) else len(nog[k-len(keys)])-1
 if any(not 0<=i<len(keys)+len(nog) or not 0<=j<len(keys)+len(nog) or i==j or not 0<v<p for i,j,v in terms):return False
 for a,b,v in terms:
  s=0
  for i,d0 in enumerate(d):
   vals={coef(i,j,a)+coef(i,j,b) for j in bits(d0)}
   if len(vals)!=1:return False
   s+=next(iter(vals))
  if s!=rhs(a)+rhs(b):return False
 total=0
 for i,d0 in enumerate(d):
  vals={sum(v*coef(i,j,a) for a,b,v in terms)%p for j in bits(d0)}
  if len(vals)!=1:return False
  total+=next(iter(vals))
 return (sum(v*rhs(a) for a,b,v in terms)-total)%p!=0
def fixture(n,k,seed,p,bad):
 r=np.random.default_rng(seed);A=r.integers(1,35,size=(k,n,4),dtype=np.int64)
 v=r.integers(1,p,size=k-1,dtype=np.int64);A[-1]=(np.tensordot(v,A[:-1],axes=1)%p)+p*r.integers(1,10,size=(n,4))
 K=r.integers(80,130,size=(k,n));B=K[:,:,None]-A;Z=np.concatenate([A,B],axis=0);plan=r.integers(0,4,size=n)
 cap=Z[:,np.arange(n),plan].sum(axis=1);cap[k-1]+=int(bad);cap[2*k-1]-=int(bad);perm=r.permutation(2*k);Z=Z[perm];cap=cap[perm]
 c=([[{('r',j):int(Z[j,i,x]) for j in range(2*k)} for x in range(4)] for i in range(n)],{('r',j):int(v) for j,v in enumerate(cap)},[])
 if not bad:assert verify(c,plan.tolist())
 return c
def run():
 small=0;out=[]
 for seed in range(60):
  p=(2,3,5)[seed%3];c=fixture(4+seed%2,3,991+seed,p,seed%2==0);E=Bank(c);d=dom(c);z,n=discover(E,d)
  ref=any(verify(c,x) for x in itertools.product(*(bits(a) for a in d)))
  assert ref==(seed%2==1) and bool(z)==(not ref)
  if z:assert replay(c,d,z)
  small+=1
 print('SMALL',small,flush=True)
 for n,k in [(20,5),(60,10),(120,20),(250,50),(1000,100)]:
  for bad in (False,True):
   c=fixture(n,k,711+n,3,bad);E=Bank(c);d=dom(c);t=time.perf_counter();z,pairs=discover(E,d);ms=(time.perf_counter()-t)*1000
   assert bool(z)==bad
   vm=0
   if z:
    t=time.perf_counter();assert replay(c,d,z);vm=(time.perf_counter()-t)*1000
    assert not replay(c,d,dict(z,terms=z['terms'][:-1]))
   # Positive LP status only indicates numerical relaxation feasibility.
   lp_feasible=lp(E,d,.8) is not None if n<=120 else None
   row=dict(n=n,resources=2*k,pairs=pairs,contradiction=bad,certified=bool(z),proof_terms=len(z['terms']) if z else 0,lp_feasible=lp_feasible,ms=round(ms,2),replay_ms=round(vm,2),certificate=z)
   out.append(row);print(json.dumps({k:v for k,v in row.items() if k!='certificate'}),flush=True);(P/'r124-modular-results.json').write_text(json.dumps(dict(small=small,rows=out),indent=2))
if __name__=='__main__':run()
