import numpy as np,random,collections,itertools,time,json
from pathlib import Path
from r117_active import make,derive,count,brute_vec
from r117_reduction import rank_mod,reduce,truth
P=Path(__file__).parent
def original_dp(v,K,m):
 # Independent coordinates from generation, no use of inferred basis or its reconstructed coefficients.
 X=(K+m*m)//(2*m);Y=K+1
 a=np.zeros((X+1,Y+1),dtype=object);a[0,0]=1
 for x,y in v:
  if x<=X and y<=Y:a[x:,y:]+=a[:X+1-x,:Y+1-y].copy()
 return sum(int(a[x,y]) for x in range(X+1) for y in range(Y+1) if all(2*t*x+y<=K+t*t for t in range(1,m+1)))
def enumerate_boundaries(v,K,m):
 # Independent tree traversal, count actual labelled subsets rather than load-mask grouped DP.
 n=len(v);F=M=X=0;limit=[min(K+t*t-2*t*x for t in range(1,m+1)) for x in range((K+m*m)//(2*m)+1)]
 def ok(x,y):return x<len(limit) and y<=limit[x]
 def rec(i,x,y,chosen,mask):
  nonlocal F,M,X
  F+=1
  if not any(ok(x+a,y+b) for j,(a,b) in enumerate(v) if not mask>>j&1):X+=1
  for j in range(i,n):
   a,b=v[j];u,w=x+a,y+b
   if ok(u,w):rec(j+1,u,w,chosen+[(a,b)],mask|1<<j)
   elif all(ok(u-c,w-d) for c,d in chosen):M+=1
 rec(0,0,0,[],0)
 return F,M,X
def fullrank(m,seed):
 rng=np.random.default_rng(seed);n=2*m+20;A=rng.integers(1,4,size=(m,n),dtype=np.int64);a=4*m
 for j in range(m):A[j,j]=a;A[j,j+m]=a
 b=np.full(m,2*a-1,dtype=np.int64)
 assert rank_mod(A)==m
 for j in range(m):
  mask=(1<<j)|(1<<(j+m));assert not truth(A[j:j+1],b[j:j+1],mask) and truth(np.delete(A,j,axis=0),np.delete(b,j),mask)
  assert truth(A,b,1<<j) and truth(A,b,1<<(j+m))
 return A,b
def run():
 out=[]
 for m,n in [(5,80),(10,80),(20,80),(50,80),(50,200)]:
  A,b,v,ix,K=make(m,n,771+m+n);X,Y,c=derive(A,b);f,*_=count(A,b,X,Y,c);t=time.perf_counter();z=original_dp(v,K,m);assert z==f
  row=dict(n=n,active=m,count=str(z),independent_coordinate_dp_ms=round((time.perf_counter()-t)*1000,2),match=True)
  if m==5:
   t=time.perf_counter();a=enumerate_boundaries(v,K,m);assert a==(25211,17220,5331);row['independent_boundaries']=list(a);row['boundary_ms']=round((time.perf_counter()-t)*1000,2)
  out.append(row);print('AUDIT',row,flush=True)
 results=[]
 for m in (5,10,20,50):
  A,b=fullrank(m,421+m);t=time.perf_counter();k,p=reduce(A,b);assert len(k)==m and not p
  row=dict(n=A.shape[1],constraints=m,exact_rank=m,active=m,removed=0,density=1.0,ms=round((time.perf_counter()-t)*1000,2));results.append(row);print('FULLRANK',row,flush=True)
 (P/'r117-audit-results.json').write_text(json.dumps(dict(audit=out,full_rank=results),indent=2))
if __name__=='__main__':run()
