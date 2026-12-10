import numpy as np, collections,math,itertools,time,json,random
from pathlib import Path
from r136_join import half,JoinLimit
from r135_propagation import reorder,PropDiagram
from r126_ragged import make,cpw
from r120_bnb import bits,dom
from r131_discovery import worlds,ref
from r109_global import fingerprint
from r108_diverse import verify
P=Path(__file__).parent
class Index:
 def __init__(self,c,seconds=20,reverse=False):
  t=time.perf_counter();self.c=c;E=PropDiagram(c,100000,seconds);self.full=dom(c);self.n=E.n
  ok=E.filter(0,E.B);self.empty=ok is None
  if self.empty:return
  self.choices=[np.flatnonzero(ok[E.off[i]:E.off[i+1]]) for i in range(E.n)];A=[a[js] for a,js in zip(E.A,self.choices)]
  base=[a.min(axis=0) for a in A];B=E.B-sum(base,np.zeros_like(E.B));A=[a-v for a,v in zip(A,base)]
  ids=list(range(E.n));cut=min(range(1,E.n),key=lambda i:abs(sum(math.log(len(A[j])) for j in ids[:i])-sum(math.log(len(A[j])) for j in ids[i:])))
  self.L=ids[:cut];self.R=ids[cut:]
  if reverse:self.L,self.R=self.R,self.L
  self.a,self.ac=half(A,B,self.L,limit=600000);self.b,self.bc=half(A,B,self.R,limit=600000);self.B=B
  self.cache=[];order=[];mem=0;n=len(self.b)
  for k in range(len(B)):
   a,b=self.a[:,k],self.b[:,k];mx=int(b.max())
   if B[k]>=int(a.max())+mx:continue
   x=np.unique(B[k]-a);x=x[(x>=0)&(x<mx)];mem+=(n+7)//8*len(x)
   if mem>100_000_000:raise JoinLimit('index_memory')
   h={int(v):int.from_bytes(np.packbits(b<=v,bitorder='little').tobytes(),'little') for v in x};self.cache.append((k,h,mx))
   order.append((float(np.mean(np.searchsorted(np.sort(b),B[k]-a,side='right'))),len(self.cache)-1))
  self.cache=[self.cache[j] for _,j in sorted(order)];self.mask=(1<<n)-1
  self.mem=mem;self.build_ms=(time.perf_counter()-t)*1000
  self.lopts=self.decode_all(self.ac,self.L);self.ropts=self.decode_all(self.bc,self.R)
  self.r_masks={}
  for h,i in enumerate(self.R):
   for j in self.choices[i]:self.r_masks[i,int(j)]=int.from_bytes(np.packbits(self.ropts[:,h]==j,bitorder='little').tobytes(),'little')
  if time.perf_counter()-t>seconds:raise JoinLimit('build_time')
 def decode_all(self,codes,ids):
  z=codes.copy();out=[]
  for i in ids:
   q=len(self.choices[i]);out.append(self.choices[i][z%q]);z//=q
  return np.stack(out,axis=1)
 def filter(self,d):
  a=np.ones(len(self.a),dtype=bool);b=self.mask
  for h,i in enumerate(self.L):a&=np.isin(self.lopts[:,h],bits(d[i]))
  for i in self.R:
   x=0
   for j in bits(d[i]):x|=self.r_masks.get((i,j),0)
   b&=x
  return np.flatnonzero(a),b
 def count(self,d,seconds=20,first=False):
  if self.empty:return 0,None,0
  t=time.perf_counter();ids,base=self.filter(d);count=0;plan=None;checks=0
  if not base:return 0,None,0
  for h,i in enumerate(ids):
   if h%256==0 and time.perf_counter()-t>seconds:raise JoinLimit('query_time')
   z=base;v=self.a[i]
   for k,h0,mx in self.cache:
    x=int(self.B[k]-v[k])
    if x<0:z=0;break
    if x<mx:z&=h0[x];checks+=1
    if not z:break
   if z:
    if plan is None:
     j=(z&-z).bit_length()-1;plan=[0]*self.n
     for g,v0 in zip(self.L,self.lopts[i]):plan[g]=int(v0)
     for g,v0 in zip(self.R,self.ropts[j]):plan[g]=int(v0)
     assert verify(self.c,plan) and all(a>>j&1 for a,j in zip(d,plan))
    if first:return 1,plan,checks
    count+=z.bit_count()
  return count,plan,checks
 def raw_count(self,d,seconds=25):
  # Independent comparison-based orthant counting; no bitset operations.
  if self.empty:return 0
  t=time.perf_counter();ids,_=self.filter(d);ok=np.ones(len(self.b),dtype=bool)
  for h,i in enumerate(self.R):ok&=np.isin(self.ropts[:,h],bits(d[i]))
  b=self.b[ok]
  if not len(b):return 0
  order=np.argsort((self.B+1)/(self.a.max(axis=0)+b.max(axis=0)+1));k=int(order[0]);k2=int(order[1]);ix=np.argsort(b[:,k]);b=b[ix];ix2=np.argsort(b[:,k2])
  h=np.searchsorted(b[:,k],self.B[k]-self.a[ids,k],side='right');h2=np.searchsorted(b[ix2,k2],self.B[k2]-self.a[ids,k2],side='right')
  count=0
  for q,i in enumerate(ids):
   if q%128==0 and time.perf_counter()-t>seconds:raise JoinLimit('raw_audit_time')
   v=b[:h[q]] if h[q]<=h2[q] else b[ix2[:h2[q]]];count+=int(np.count_nonzero(np.all(v<=self.B-self.a[i],axis=1)))
  return count
def run():
 sm=collections.Counter();out=[]
 for seed in range(36):
  c,_=make(4+seed%3,5,99121+seed,'dense',True);E=Index(c);F=worlds(c);r=random.Random(seed)
  for j in range(12):
   d=tuple(r.randrange(1,v+1) for v in dom(c));a,p,k=E.count(d);b=sum(all(v>>j&1 for v,j in zip(d,x)) for x in F);assert a==b==E.raw_count(d)
   sm.update(queries=1,possible=int(a>0),impossible=int(a==0))
 print('SMALL',dict(sm),flush=True)
 for n,seed,m in [(24,8113,6),(32,8114,6),(60,7114,15)]:
  c,_=make(n,m,seed,'dense',True);z,p=reorder(c);row=dict(n=n,model=fingerprint(c));t=time.perf_counter()
  try:
   E=Index(z);a,w,k=E.count(dom(z),20);row.update(status='complete_symbolic',assignments=a,build_ms=round(E.build_ms,2),left=len(E.a),right=len(E.b),cartesian_pairs=len(E.a)*len(E.b),index_bytes=E.mem,checks=k,count_ms=round((time.perf_counter()-t)*1000-E.build_ms,2))
   if n==24:assert a==6337
   R=Index(z,reverse=True);b,_,_=R.count(dom(z),20);assert a==b;row['reverse_count']=b
   try:b=E.raw_count(dom(z),12);assert a==b;row['comparison_audit']=True
   except JoinLimit as e:row['comparison_audit']=str(e)
   r=random.Random(seed);stats=collections.Counter();ev=[]
   for j in range(16):
    d=tuple(v if r.random()<.45 else r.randrange(1,v+1) for v in dom(z));v,p0,k=E.count(d,5);b,_,_=R.count(d,5);assert v==b
    st,p1=cpw(z,d,.5);assert st=='unknown' or (st=='possible')==bool(v)
    stats.update(possible=int(v>0),impossible=int(v==0),cp_resolved=int(st!='unknown'));ev.append(dict(domain=d,count=v,witness=p0))
   row['queries']=dict(stats)
   (P/f'r136-index-{n}-evidence.json').write_text(json.dumps(dict(model=row['model'],order=p,queries=ev),separators=(',',':')))
  except JoinLimit as e:row['reason']=str(e);row.setdefault('status','unknown')
  row['elapsed_ms']=round((time.perf_counter()-t)*1000,2);out.append(row);print(row,flush=True);(P/'r136-index-results.json').write_text(json.dumps(dict(small=dict(sm),rows=out),indent=2))
if __name__=='__main__':run()
