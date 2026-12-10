import json,time,random,itertools,math
from pathlib import Path
import numpy as np
from ortools.sat.python import cp_model
P=Path(__file__).parent
def eliminate(A,b,p):
 # GF(p) row elimination; track proof coefficients over ORIGINAL equality rows.
 m,n=A.shape;R=np.column_stack((A%p,b%p)).astype(np.int64);T=np.eye(m,dtype=np.int64);rank=0;piv=[]
 for j in range(n):
  ids=np.flatnonzero(R[rank:,j])
  if not len(ids):continue
  k=rank+int(ids[0]);R[[rank,k]]=R[[k,rank]];T[[rank,k]]=T[[k,rank]]
  v=pow(int(R[rank,j]),-1,p);R[rank]=(R[rank]*v)%p;T[rank]=(T[rank]*v)%p
  f=R[:,j].copy();f[rank]=0
  nz=np.flatnonzero(f)
  if len(nz):
   R[nz]=(R[nz]-f[nz,None]*R[rank])%p;T[nz]=(T[nz]-f[nz,None]*T[rank])%p
  piv.append(j);rank+=1
  if rank==m:break
 bad=np.flatnonzero((R[:,:n]==0).all(axis=1)&(R[:,n]!=0))
 if len(bad):return dict(status='inconsistent',rank=rank,proof=T[int(bad[0])].tolist(),fixed=[])
 fixed=[]
 for i,j in enumerate(piv):
  if np.count_nonzero(R[i,:n])==1:fixed.append((j,int(R[i,n]),T[i].tolist()))
 return dict(status='no_modular_conflict',rank=rank,proof=None,fixed=fixed)
def check(A,b,p,coeff,target=None):
 # Independent integer arithmetic, explicit residues, not elimination state.
 m,n=A.shape
 if len(coeff)!=m or any(type(v)!=int or not 0<=v<p for v in coeff):return False
 c=[sum(coeff[i]*int(A[i,j]) for i in range(m))%p for j in range(n)]
 r=sum(coeff[i]*int(b[i]) for i in range(m))%p
 if target is None:return not any(c) and r!=0
 j,v=target;return r==v and c[j]==1 and sum(c)==1
def make(n,m,p,seed,bad):
 rng=np.random.default_rng(seed);A=rng.integers(1,40,size=(m-1,n),dtype=np.int64);x=rng.integers(0,5,size=n,dtype=np.int64);coef=rng.integers(1,p,size=m-1,dtype=np.int64)
 # Last equality is dependent mod p, but not over rationals: positive random multiples of p.
 row=(coef@A)%p+p*rng.integers(1,8,size=n,dtype=np.int64)
 A=np.vstack([A,row]);b=A@x
 if bad:b[-1]+=1
 return A,b,x
def cp(A,b):
 m,n=A.shape;M=cp_model.CpModel();x=[M.new_int_var(0,4,'') for _ in range(n)]
 for a,y in zip(A,b):M.add(sum(int(v)*z for v,z in zip(a,x))==int(y))
 s=cp_model.CpSolver();s.parameters.num_search_workers=1;s.parameters.max_time_in_seconds=1;v=s.solve(M)
 return 'inconsistent' if v==cp_model.INFEASIBLE else 'possible' if v in (cp_model.OPTIMAL,cp_model.FEASIBLE) else 'unknown'
def run():
 rng=random.Random(941);small=0;inconsistent=0;fixed_count=0
 # Compare full modular solution families with independent exhaustive enumeration.
 for p in (2,3,5):
  for seed in range(40):
   n=5;m=4;A,b,x=make(n,m,p,seed,seed%2==0)
   z=eliminate(A,b,p);worlds=[q for q in itertools.product(range(p),repeat=n) if np.all((A@np.array(q)-b)%p==0)]
   assert (z['status']=='inconsistent')==(not worlds)
   if not worlds:assert check(A,b,p,z['proof']);inconsistent+=1
   else:
    fixed={(j,next(iter({q[j] for q in worlds}))) for j in range(n) if len({q[j] for q in worlds})==1}
    assert {(j,v) for j,v,c in z['fixed']}==fixed
    for j,v,c in z['fixed']:assert check(A,b,p,c,(j,v));fixed_count+=1
   small+=1
 out=[]
 for n,m in [(20,8),(100,30),(500,80),(1000,120),(5000,120)]:
  for p in (3,5):
   A,b,x=make(n,m,p,317+n,True);t=time.perf_counter();z=eliminate(A,b,p);ms=(time.perf_counter()-t)*1000
   assert z['status']=='inconsistent';t=time.perf_counter();assert check(A,b,p,z['proof']);vm=(time.perf_counter()-t)*1000
   assert not check(A,b,p,[0]*m)
   A0,b0,x0=make(n,m,p,317+n,False);assert np.array_equal(A,A0) and np.array_equal(A0@x0,b0);assert not check(A0,b0,p,z['proof'])
   cp_bad=cp(A,b) if n<=20 else 'not_run';cp_good=cp(A0,b0) if n<=20 else 'not_run'
   assert cp_bad!='possible' and cp_good!='inconsistent'
   row=dict(n=n,equalities=m,nonzeros=int(np.count_nonzero(A)),unique_columns=len(set(map(tuple,A.T))),prime=p,proof_rows=sum(v!=0 for v in z['proof']),rank=z['rank'],extract_ms=round(ms,2),verify_ms=round(vm,2),control_verified=True,cp_bad=cp_bad,cp_good=cp_good)
   out.append(row);print(json.dumps(row),flush=True);(P/'r114-algebra-results.json').write_text(json.dumps(dict(brute=small,inconsistent=inconsistent,fixed_certificates=fixed_count,rows=out),indent=2))
 print('BRUTE',small,inconsistent,fixed_count,flush=True)
if __name__=='__main__':run()
