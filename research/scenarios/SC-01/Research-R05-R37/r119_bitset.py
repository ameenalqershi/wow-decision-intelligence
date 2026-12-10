import json,time,math,random,collections
from pathlib import Path
import numpy as np
from r119_bounds import make,exact
from r117_reduction import rank_mod
P=Path(__file__).parent
class Limit(Exception):pass
def loads(A):
 n=A.shape[1];z=np.zeros((A.shape[0],1),dtype=np.int32)
 for i in range(n):z=np.concatenate((z,z+A[:,i:i+1]),axis=1)
 return z
def solve(A,b,seconds=8,mem=240*1024*1024):
 t=time.perf_counter();m,n=A.shape;l=n//2;r=n-l;L=1<<l;R=1<<r
 if n>34 or L*((R+7)//8)>mem:raise Limit('bitset_table_memory')
 a=loads(A[:,:l]);z=loads(A[:,l:]);valid=np.all(a<=b[:,None],axis=0)
 # Cache threshold predicates as exact bitsets, each bit represents an entire right subset.
 allmask=(1<<R)-1;tables=[];sizes=0
 for j in range(m):
  thresholds=np.unique(b[j]-a[j,valid]);tab={}
  for v in thresholds:
   if time.perf_counter()-t>seconds:raise Limit('time')
   q=int.from_bytes(np.packbits(z[j]<=v,bitorder='little').tobytes(),'little')
   tab[int(v)]=q;sizes+=(q.bit_length()+7)//8
   if sizes>mem//2:raise Limit('threshold_memory')
  tables.append(tab)
 order=sorted(range(m),key=lambda j:b[j]/max(1,A[j].sum()))
 f=[0]*L;F=0
 for i in np.flatnonzero(valid):
  mask=allmask
  for j in order:
   mask&=tables[j][int(b[j]-a[j,i])]
   if not mask:break
  f[i]=mask;F+=mask.bit_count()
  if i%128==0 and time.perf_counter()-t>seconds:raise Limit('time')
 # Transform right-neighbour tests to bit operations on the original exact feasibility table.
 ones=[]
 for j in range(r):
  k=1<<j;ones.append(allmask//((1<<k)+1)<<k)
 M=X=0
 for i in range(L):
  v=f[i];mn=allmask^v;mx=v
  for j in range(l):
   k=1<<j
   if i&k:mn&=f[i^k]
   else:mx&=allmask^f[i|k]
   if not (mn or mx):break
  if mn or mx:
   for j,o in enumerate(ones):
    k=1<<j
    if mn:mn&=(allmask^o)|(v<<k & o)
    if mx:mx&=o|((allmask^v)>>k & (allmask^o))
    if not (mn or mx):break
   M+=mn.bit_count();X+=mx.bit_count()
  if i%256==0 and time.perf_counter()-t>seconds:raise Limit('time')
 return (F,M,X),dict(ms=round((time.perf_counter()-t)*1000,2),left_valid=int(valid.sum()),table_bytes=sizes,split=[l,r])
def run():
 for seed in range(100):
  A,b=make(6+seed%6,3+seed%5,171+seed,'mixed' if seed%2 else 'random')
  v,_=solve(A,b);assert v==tuple(sum(a) for a in exact(A,b))
 print('BRUTE 100',flush=True)
 out=[]
 for n,m in [(20,5),(24,10),(28,20),(30,50),(32,50),(34,50),(40,50)]:
  # m can exceed n; rank measured exactly via full row/column rank modulo prime
  A,b=make(n,m,819+n,'mixed');row=dict(n=n,rows=m,rank=rank_mod(A),density=1.)
  t=time.perf_counter()
  try:
   v,s=solve(A,b,seconds=10);row.update(status='complete',counts=list(map(str,v)),**s)
   if n<=20:assert v==tuple(sum(a) for a in exact(A,b));row['independent_brute']=True
   # permutation and split changes exercise the bitset implementation, not independent mathematics
   if n<=30:
    p=np.random.default_rng(n).permutation(n);q,_=solve(A[:,p],b,seconds=10);assert q==v;row['permutation_match']=True
  except Limit as e:row.update(status='unknown',reason=str(e))
  row['total_ms']=round((time.perf_counter()-t)*1000,2);out.append(row);print(json.dumps(row),flush=True);(P/'r119-bitset-results.json').write_text(json.dumps(dict(brute=100,rows=out),indent=2))
if __name__=='__main__':run()
