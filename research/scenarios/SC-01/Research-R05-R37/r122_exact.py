import numpy as np, math, itertools, random, time, json, collections
from pathlib import Path
from r122_bank import make,Bank,queries
from r120_bnb import bits,dom
from r108_diverse import verify
P=Path(__file__).parent
class Limit(Exception):pass
def halves(A,b,ids,maxstates=300000):
 # Remove branches whose remaining nonnegative loads cannot fit.
 s=np.zeros((1,A.shape[2]),dtype=np.int64);codes=np.zeros(1,dtype=np.uint64)
 for i in ids:
  v=[];z=[]
  for j in range(A.shape[1]):
   x=s+A[i,j];ok=np.all(x<=b,axis=1)
   v.append(x[ok]);z.append(codes[ok]|np.uint64(j<<(2*i)))
  if sum(map(len,z))>maxstates:raise Limit('half_states')
  s=np.concatenate(v,axis=0);codes=np.concatenate(z)
 return s,codes
def count(c,ds,seconds=10):
 t=time.perf_counter();E=Bank(c);n=E.n;A=E.A;B=E.b
 assert E.k==4 and n<=30
 a=A.min(axis=1);A=A-a[:,None,:];b=B-a.sum(axis=0)
 assert np.all(b>=0)
 left,lc=halves(A,b,range(n//2));right,rc=halves(A,b,range(n//2,n))
 if not len(left) or not len(right):return [0]*len(ds),dict(left=len(left),right=len(right),ms=0)
 # Sort constraints by standardized slack; skip rows provably redundant on these half-load sets.
 active=[j for j in range(len(b)) if left[:,j].max()+right[:,j].max()>b[j]]
 active.sort(key=lambda j:(b[j]-left[:,j].mean()-right[:,j].mean())/max(.01,float(left[:,j].std()+right[:,j].std())))
 def bitmask(a):return int.from_bytes(np.packbits(a,bitorder='little').tobytes(),'little')
 mask=(1<<len(right))-1;tabs={};mem=0
 for j in active:
  tab={}
  for v in np.unique(b[j]-left[:,j]):
   z=bitmask(right[:,j]<=v);tab[int(v)]=z;mem+=(z.bit_length()+7)//8
   if mem>100*1024*1024 or time.perf_counter()-t>seconds:raise Limit('threshold_budget')
  tabs[j]=tab
 # Each query is an arbitrary conjunction of operation option-set predicates.
 rightq=[];leftq=[]
 for d in ds:
  x=np.ones(len(left),dtype=bool);y=np.ones(len(right),dtype=bool)
  for i,v in enumerate(d):
   if v==15:continue
   if i<n//2:x&=((v>>((lc>>(2*i))&3).astype(np.int64))&1)!=0
   else:y&=((v>>((rc>>(2*i))&3).astype(np.int64))&1)!=0
  leftq.append(x);rightq.append(bitmask(y))
 # No table of pairs retained. Each row represents compatible right assignments, counted exactly.
 ans=[0]*len(ds)
 for i,row in enumerate(left):
  z=mask
  for j in active:
   z&=tabs[j][int(b[j]-row[j])]
   if not z:break
  if z:
   for k,rm in enumerate(rightq):
    if leftq[k][i]:ans[k]+=(z&rm).bit_count()
  if i%512==0 and time.perf_counter()-t>seconds:raise Limit('time')
 return ans,dict(left=len(left),right=len(right),active=len(active),threshold_bytes=mem,ms=round((time.perf_counter()-t)*1000,2))
def brute(c,ds):
 # Independent reference: direct feasibility check over all original options.
 ans=[0]*len(ds)
 for p in itertools.product(range(4),repeat=len(c[0])):
  if not verify(c,p):continue
  for i,d in enumerate(ds):
   if all(v>>j&1 for v,j in zip(d,p)):ans[i]+=1
 return ans
def dfs(c,ds):
 # Independent prefix enumeration with exact row residuals, no bitsets or half split.
 E=Bank(c);A=E.A;b=E.b;n=E.n;mn=A.min(axis=1);A=A-mn[:,None,:];b=b-mn.sum(axis=0)
 counts=[0]*len(ds);visited=0
 def rec(i,remaining,qs):
  nonlocal visited
  visited+=1
  if i==n:
   for q in qs:counts[q]+=1
   return
  for j in range(4):
   r=remaining-A[i,j]
   if np.any(r<0):continue
   z=[q for q in qs if ds[q][i]>>j&1]
   if z:rec(i+1,r,z)
 rec(0,b,list(range(len(ds))))
 return counts,visited
def run():
 out=[];checks=0
 for s in range(30):
  n=5+s%3;c=make(n,5,811+s,.0);ds=[dom(c)]+list(queries(c,s,8));v,_=count(c,ds);assert v==brute(c,ds);checks+=len(ds)
 print('BRUTE',30,checks,flush=True)
 for n,m in [(10,10),(12,15),(14,20),(16,25),(18,30),(20,40),(22,50),(24,50)]:
  c=make(n,m,441+n,0.0);ds=[dom(c)]+list(queries(c,771+n,16));row=dict(n=n,resources=m,logical=len(c[2]),queries=len(ds),worlds=str(4**n))
  try:
   v,s=count(c,ds);row.update(status='complete',counts=v,**s)
   if n<=12:
    u,visited=dfs(c,ds);assert v==u;row['independent_dfs_nodes']=visited
  except Limit as e:row.update(status='unknown',reason=str(e))
  out.append(row);print(json.dumps(row),flush=True);(P/'r122-exact-results.json').write_text(json.dumps(dict(brute_cases=30,brute_queries=checks,rows=out),indent=2))
if __name__=='__main__':run()
