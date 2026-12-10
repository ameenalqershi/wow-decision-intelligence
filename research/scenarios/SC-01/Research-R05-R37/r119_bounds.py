import json,time,math,random,collections,functools,itertools
from pathlib import Path
import numpy as np
from r117_reduction import rank_mod
P=Path(__file__).parent
def row_count(a,b):
 n=len(a);width=n+1;mask=(1<<((b+1)*width))-1;digit=(1<<width)-1
 dp=[1]+[0]*n
 for i,v in enumerate(a):
  v=int(v)
  if v>b:continue
  for k in range(i+1,0,-1):dp[k]=(dp[k]+(dp[k-1]<<(v*width)))&mask
 return [z%digit for z in dp] # coefficient sum < digit for every fixed cardinality, n>=2
def bounds(A,b):
 m,n=A.shape;N=[math.comb(n,k) for k in range(n+1)]
 low=N.copy();high=N.copy()
 for a,c in zip(A,b):
  f=row_count(a,int(c))
  for k in range(n+1):low[k]-=N[k]-f[k];high[k]=min(high[k],f[k])
 low=[max(0,x) for x in low]
 il=[a-v for a,v in zip(N,high)];iu=[a-v for a,v in zip(N,low)]
 ml=[0]*(n+1);mu=[0]+[min(iu[k],high[k-1]*(n-k+1)//k) for k in range(1,n+1)]
 xl=[0]*(n+1);xu=[min(high[k],iu[k+1]*(k+1)//(n-k)) for k in range(n)]+[high[n]]
 return N,[low,ml,xl],[high,mu,xu]
def sample(A,b,k,s,rng):
 n=A.shape[1];out=[0,0,0]
 for _ in range(s):
  ids=rng.sample(range(n),k);v=A[:,ids].sum(axis=1);ok=bool(np.all(v<=b));out[0]+=ok
  if ok:
   rem=np.ones(n,dtype=bool);rem[ids]=False
   out[2]+=bool(np.all(np.any(v[:,None]+A[:,rem]>b[:,None],axis=0)))
  else:
   out[1]+=bool(np.all(v[:,None]-A[:,ids]<=b[:,None]))
 return out
def confidence(s,den,tail_den):
 # exact rational grid Clopper-Pearson inversion, no floating point tail evaluation
 base=den**s
 @functools.lru_cache(None)
 def lower(x):
  if x==0:return 0
  def reject(a):
   if a==0:return True
   if a==den:return False
   term=a**s;z=term
   for j in range(s,x,-1):
    term=term*j*(den-a)//((s-j+1)*a);z+=term
    if z*tail_den>base:return False
   return z*tail_den<=base
  l,h=0,den
  while h-l>1:
   mid=(l+h)//2
   if reject(mid):l=mid
   else:h=mid
  return l
 return lambda x:(lower(x),den-lower(s-x))
def estimate(A,b,seed,s=256):
 t=time.perf_counter();N,L,U=bounds(A,b);n=A.shape[1];D=4096;ci=confidence(s,D,600*(n+1));rng=random.Random(seed);L2=[r.copy() for r in L];U2=[r.copy() for r in U];draws=0
 for k in range(n+1):
  if all(L[j][k]==U[j][k] for j in range(3)):continue
  obs=sample(A,b,k,s,rng);draws+=s
  for j,x in enumerate(obs):
   if L[j][k]==U[j][k]:continue
   l,u=ci(x);L2[j][k]=max(L[j][k],(N[k]*l+D-1)//D);U2[j][k]=min(U[j][k],N[k]*u//D)
   if L2[j][k]>U2[j][k]:raise RuntimeError('confidence interval contradicts deterministic bound')
 # feasible and infeasible complement; boundary bounds use layer cardinality.
 return dict(deterministic=[[str(sum(l)),str(sum(u))] for l,u in zip(L,U)],confidence99=[[str(sum(l)),str(sum(u))] for l,u in zip(L2,U2)],draws=draws,ms=round((time.perf_counter()-t)*1000,2)),(L,U,L2,U2)
def exact(A,b):
 n=A.shape[1];z=np.arange(1<<n,dtype=np.uint32);bits=((z[:,None]>>np.arange(n))&1).astype(np.int64);f=np.all(bits@A.T<=b,axis=1);m=~f;x=f.copy()
 for i in range(n):
  bit=1<<i;m&=((z&bit)==0)|f[z&~np.uint32(bit)];x&=((z&bit)!=0)|~f[z|bit]
 k=bits.sum(axis=1);return [[int(np.count_nonzero(a&(k==j))) for j in range(n+1)] for a in (f,m,x)]
def make(n,m,seed,profile):
 r=np.random.default_rng(seed);A=r.integers(1,20,size=(m,n),dtype=np.int64)
 if profile=='mixed':A*=r.integers(1,4,size=(m,1));A+=r.integers(0,4,size=(m,n))
 b=A.sum(axis=1)*r.uniform(.22,.45,size=m);return A,b.astype(np.int64)
def run():
 checks=0;miss=0
 for seed in range(80):
  A,b=make(6+seed%5,3+seed%4,661+seed,'mixed' if seed%2 else 'random');N,L,U=bounds(A,b);ref=exact(A,b)
  assert all(l<=v<=u for a,c,d in zip(L,ref,U) for l,v,u in zip(a,c,d))
  # compare exact one-row distribution to brute using original matrix
  assert row_count(A[0],int(b[0]))==exact(A[:1],b[:1])[0]
  a,(L,U,L2,U2)=estimate(A,b,seed,128)
  miss+=not all(l<=v<=u for a,c,d in zip(L2,ref,U2) for l,v,u in zip(a,c,d));checks+=1
 print('BRUTE',checks,'confidence misses',miss,flush=True)
 out=[]
 for n,m,p in [(20,5,'random'),(40,10,'mixed'),(80,20,'random'),(120,50,'random'),(120,50,'mixed'),(200,50,'random')]:
  A,b=make(n,m,123 if n==120 and p=='random' else 771+n,p)
  if n==120 and p=='random':b=A.sum(axis=1)//3 # exact same adversarial fixture as R118
  assert rank_mod(A)==m
  a,_=estimate(A,b,n+1,384);row=dict(n=n,rank=m,profile=p,density=1.,**a)
  if n==20:
   ref=[sum(r) for r in exact(A,b)];assert all(int(l)<=v<=int(u) for (l,u),v in zip(a['deterministic'],ref));row['exact']=ref
  out.append(row);print(json.dumps(row),flush=True);(P/'r119-bounds-results.json').write_text(json.dumps(dict(brute=checks,confidence_misses=miss,rows=out),indent=2))
if __name__=='__main__':run()
