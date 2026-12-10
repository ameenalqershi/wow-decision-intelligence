import numpy as np,math,time,json,collections
from pathlib import Path
from r119_bitset import loads,Limit
from r119_bounds import make,exact
from r117_reduction import rank_mod
P=Path(__file__).parent
def solve(A,b,seconds=12,mem=240*1024*1024):
 t=time.perf_counter();m,n=A.shape;l=n//2;r=n-l
 if max(l,r)>20:raise Limit('half_width')
 a=loads(A[:,:l]);z=loads(A[:,l:])
 vl=np.all(a<=b[:,None],axis=0);vr=np.all(z<=b[:,None],axis=0)
 li=np.flatnonzero(vl);ri=np.flatnonzero(vr);L=len(li);R=len(ri)
 if L*((R+7)//8)>mem//2:raise Limit('compressed_table_memory')
 mask=(1<<R)-1;z=z[:,ri];tables=[];sizes=0
 for j in range(m):
  tab={}
  for v in np.unique(b[j]-a[j,li]):
   q=int.from_bytes(np.packbits(z[j]<=v,bitorder='little').tobytes(),'little');tab[int(v)]=q;sizes+=(q.bit_length()+7)//8
   if sizes>mem//2 or time.perf_counter()-t>seconds:raise Limit('threshold_budget')
  tables.append(tab)
 order=sorted(range(m),key=lambda j:b[j]/max(1,A[j].sum()));f={};F=0
 for ii,i in enumerate(li):
  q=mask
  for j in order:
   q&=tables[j][int(b[j]-a[j,i])]
   if not q:break
  f[int(i)]=q;F+=q.bit_count()
  if ii%128==0 and time.perf_counter()-t>seconds:raise Limit('time')
 # Minimal infeasible subsets with one half empty and the other infeasible by itself.
 def border(v,n):
  bad=np.flatnonzero(~v);ok=np.ones(len(bad),dtype=bool)
  for j in range(n):
   bit=1<<j;ok&=((bad&bit)==0)|v[bad&~bit]
  return int(ok.sum())
 M=border(vl,l)+border(vr,r);X=0
 lookup=np.full(1<<r,R,dtype=np.int32);lookup[ri]=np.arange(R,dtype=np.int32)
 # sentinel R is false. All proper deletions of a viable right subset are viable.
 dels=np.column_stack([lookup[ri&~(1<<j)] for j in range(r)])
 adds=np.column_stack([lookup[ri|(1<<j)] for j in range(r)])
 selected=np.column_stack([(ri>>j&1)!=0 for j in range(r)])
 def bits(q):
  return np.unpackbits(np.frombuffer(q.to_bytes((R+7)//8,'little'),dtype=np.uint8),bitorder='little')[:R].astype(bool)
 for ii,i0 in enumerate(li):
  i=int(i0);v=f[i];mn=mask^v;mx=v
  for j in range(l):
   k=1<<j
   if i&k:mn&=f[i^k]
   else:mx&=mask^f.get(i|k,0)
   if not(mn or mx):break
  if mn or mx:
   vb=np.r_[bits(v),False]
   if mn:
    ix=np.flatnonzero(bits(mn))
    M+=int(np.count_nonzero(np.all(~selected[ix]|vb[dels[ix]],axis=1)))
   if mx:
    ix=np.flatnonzero(bits(mx))
    X+=int(np.count_nonzero(np.all(selected[ix]|~vb[adds[ix]],axis=1)))
  if ii%128==0 and time.perf_counter()-t>seconds:raise Limit('time')
 return (F,M,X),dict(ms=round((time.perf_counter()-t)*1000,2),left=L,right=R,table_bytes=sizes,full_pairs=1<<n,compressed_pairs=L*R)
def run():
 for seed in range(100):
  A,b=make(6+seed%6,3+seed%5,271+seed,'mixed' if seed%2 else 'random');v,_=solve(A,b);assert v==tuple(sum(a) for a in exact(A,b)),seed
 print('BRUTE 100',flush=True)
 out=[]
 for n,m in [(24,10),(28,20),(30,50),(32,50),(34,50),(36,50),(40,50)]:
  A,b=make(n,m,819+n,'mixed');row=dict(n=n,rows=m,rank=rank_mod(A),density=1.);t=time.perf_counter()
  try:
   v,s=solve(A,b);row.update(status='complete',counts=list(map(str,v)),**s)
   if n<=30:
    from r119_bitset import solve as ref
    q,_=ref(A,b);assert q==v;row['uncompressed_match']=True
  except Limit as e:row.update(status='unknown',reason=str(e))
  row['total_ms']=round((time.perf_counter()-t)*1000,2);out.append(row);print(json.dumps(row),flush=True);(P/'r119-compressed-results.json').write_text(json.dumps(dict(brute=100,rows=out),indent=2))
if __name__=='__main__':run()
