import json,time,collections,itertools,math
from pathlib import Path
import numpy as np
from r122_bank import make,queries,Bank
from r120_bnb import bits
from r108_diverse import verify
from r123_repair import classify
P=Path(__file__).parent
def exact_restricted(E,d,limit=300000):
 A=E.A;B=E.b.copy();ds=[bits(v) for v in d];free=[]
 for i,js in enumerate(ds):
  lo=A[i,js].min(axis=0);B-=lo
  if len(js)>1:free.append((i,js,A[i,js]-lo))
 if np.any(B<0):return 0,0
 # Balance the two sides by domain cardinalities, rather than operation count.
 halves=[[],[]];sizes=[1,1]
 for i,js,a in sorted(free,key=lambda z:-len(z[1])):
  j=int(sizes[1]<sizes[0]);halves[j].append(a);sizes[j]*=len(js)
 if max(sizes)>limit*20:raise OverflowError('raw_half_budget')
 def build(rows):
  s=np.zeros((1,len(B)),dtype=np.int64)
  for a in rows:
   z=np.concatenate([s+v for v in a]);s=z[np.all(z<=B,axis=1)]
   if len(s)>limit:raise OverflowError('filtered_half_budget')
  return s
 l,r=map(build,halves)
 if not len(l) or not len(r):return 0,len(l)+len(r)
 m=len(B);mask=(1<<len(r))-1;cache={};total=0
 if len(l)*len(r)>3e10:raise OverflowError('pair_budget')
 start=time.perf_counter()
 order=np.argsort(B-l.mean(axis=0)-r.mean(axis=0))
 for z in l:
  v=mask
  for j in order:
   k=(int(j),int(B[j]-z[j]))
   if k not in cache:cache[k]=int.from_bytes(np.packbits(r[:,j]<=k[1],bitorder='little').tobytes(),'little')
   v&=cache[k]
   if not v:break
  total+=v.bit_count()
  if time.perf_counter()-start>5 or sum(x.bit_length()//8+1 for x in cache.values())>80*1024*1024:raise OverflowError('scan_budget')
 return total,len(l)+len(r)
def independent(E,d):
 A=E.A;B=E.b.copy();free=[]
 for i,v in enumerate(d):
  js=bits(v);lo=A[i,js].min(axis=0);B-=lo
  if len(js)>1:free.append(A[i,js]-lo)
 if np.any(B<0):return 0,0
 free.sort(key=lambda a:-int(a.max(axis=0).sum()));nodes=0
 def rec(k,b):
  nonlocal nodes
  nodes+=1
  if nodes>2000000:raise OverflowError('reference_budget')
  if k==len(free):return 1
  return sum(rec(k+1,b-a) for a in free[k] if np.all(a<=b))
 return rec(0,B),nodes
def run():
 out=[]
 for s in range(24):
  c=make(5+s%3,5,812+s,.0);E=Bank(c)
  for d in queries(c,521+s,4):
   a,_=exact_restricted(E,d);b,_=independent(E,d);truth=sum(verify(c,p) for p in itertools.product(*(bits(v) for v in d)));assert a==b==truth
 print('BRUTE 96',flush=True)
 c=make(20,10,811,0.0);E=Bank(c);ds=list(queries(c,100741,40))
 for j in (2,15,35):
  d=ds[j];t=time.perf_counter()
  try:
   a,states=exact_restricted(E,d);b,nodes=independent(E,d);assert a==b==0
   row=dict(query=j,count=a,half_states=states,reference_nodes=nodes,ms=round((time.perf_counter()-t)*1000,2),domain=d,status='impossible')
  except OverflowError as e:row=dict(query=j,status='unknown',reason=str(e))
  out.append(row);print(json.dumps(row),flush=True);(P/'r123-integer-results.json').write_text(json.dumps(dict(small=96,rows=out),indent=2))
if __name__=='__main__':run()
