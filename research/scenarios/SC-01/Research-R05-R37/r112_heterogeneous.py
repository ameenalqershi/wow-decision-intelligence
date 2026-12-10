import json,time,random,collections,itertools,hashlib
from pathlib import Path
from r108_diverse import verify
from r109_global import cp
P=Path(__file__).parent
def make(n,seed):
 r=random.Random(seed);H=36;M=8;W=9;T=5;rows=[];meta=[];baseline=[];special=set();cap=collections.Counter();tot=[0]*3;early=set();seen=set()
 def alloc(m,w,t,h,p,q,late=False):
  z={('stock',k,1):v for k,v in enumerate(q)}
  if not late:z.update({('stock',k,0):v for k,v in enumerate(q)})
  for a in range(h,h+p):
   z['machine',m,a]=1;z['worker',w,a]=1;z['tool',t,a]=1;z['energy',a]=1
  return z
 for i in range(1,n):
  # Unique quantity vector; independent varying time, duration, and eligible resource combinations.
  while True:
   q=tuple(r.randrange(2,120) for k in range(3))
   if q not in seen:seen.add(q);break
  for k,v in enumerate(q):tot[k]+=v
  p=r.randrange(1,8);m,w,t,h=r.randrange(M),r.randrange(W),r.randrange(T),r.randrange(H-7)
  a=(m,w,t,h,p,q);special.add((m,w,t,h));b=alloc(*a);cap.update(b)
  opts=[a]
  for k in range(3):
   x=((m+k+1)%M,(w+r.randrange(1,W))%W,(t+r.randrange(1,T))%T,r.randrange(H-7),p,q)
   if x not in opts:opts.append(x)
  opts.append((m,w,t,H+h,p,q))
  ix=list(range(len(opts)));r.shuffle(ix);meta.append([opts[j] for j in ix]);rows.append([alloc(*opts[j],late=(opts[j][3]>=H)) for j in ix]);baseline.append(ix.index(0))
 # Small interchangeable reserve operation, eligible for each reference allocation slot.
 # It has strictly smaller demand than every other operation; no symmetric regular operations.
 q=(1,1,1);opts=[(*v,1,q) for v in sorted(special)];opts.append((0,0,0,H,1,q))
 ix=list(range(len(opts)));r.shuffle(ix);meta.insert(0,[opts[j] for j in ix]);rows.insert(0,[alloc(*opts[j],late=(opts[j][3]>=H)) for j in ix]);baseline.insert(0,ix.index(len(opts)-1))
 for k in range(3):
  cap['stock',k,0]=tot[k]+1;cap['stock',k,1]=tot[k]+1
 # Late slots have enough capacity for any choice; early machine capacities remain tight.
 for row in rows:
  for z in row:
   for k in z:
    if k[0]!='stock':
     if k[-1]>=H:cap[k]=n
     else:cap.setdefault(k,0)
 assert verify((rows,dict(cap),[]),baseline)
 return (rows,dict(cap),[]),meta,baseline,H
def discover(c,meta,H):
 rows,cap,nog=c
 # Aggregate every canonical machine-time resource in the early window.
 # Derive mandatory energy using actual allowed option dictionaries.
 keys={k for k in cap if k[0]=='machine' and k[-1]<H}
 d=[{j for j,a in enumerate(r) if a[3]<H} for r in meta]
 energies=[min(sum(v for k,v in rows[i][j].items() if k in keys) for j in a) for i,a in enumerate(d)]
 lhs=sum(energies);rhs=sum(cap[k] for k in keys)
 assert lhs>rhs
 return d,keys,lhs,rhs
def audit(c,meta,base,H,d,keys,lhs,rhs):
 rows,cap,nog=c;n=len(rows)
 # Independent integer replay (recalculate all minima without stored energies).
 assert sum(min(sum(rows[i][j].get(k,0) for k in rows[i][j] if k in keys) for j in a) for i,a in enumerate(d))==lhs>rhs==sum(cap[k] for k in keys)
 assert all(a for a in d)
 # Single-resource cuts cannot prove the aggregate contradiction.
 for k in keys:
  assert sum(min(rows[i][j].get(k,0) for j in a) for i,a in enumerate(d))<=cap[k]
 # Prove every single deletion has a feasible full allocation using a local delta on one independently verified reference.
 # For any removed regular job, replace it with the special job at its original slot.
 assert verify(c,base) and base[0] not in d[0] and all(base[i] in d[i] for i in range(1,n))
 lookup={x[:4]:j for j,x in enumerate(meta[0]) if x[3]<H};late0=rows[0][base[0]]
 load=collections.Counter()
 for i,j in enumerate(base):load.update(rows[i][j])
 for i in range(1,n):
  j=lookup[meta[i][base[i]][:4]];late=next(jj for jj,x in enumerate(meta[i]) if x[3]>=H)
  delta=collections.Counter(rows[0][j]);delta.update(rows[i][late]);delta.subtract(late0);delta.subtract(rows[i][base[i]])
  assert all(0<=load[k]+v<=cap[k] for k,v in delta.items())
  assert j in d[0] and late not in d[i]
 # Optional explicit full plans on a fixed sample, independent of local delta calculation.
 for i in random.Random(n).sample(range(1,n),min(8,n-1)):
  p=base.copy();p[0]=lookup[meta[i][base[i]][:4]];p[i]=next(j for j,x in enumerate(meta[i]) if x[3]>=H);assert verify(c,p)
 # Unique complete option signatures (not merely operation IDs).
 sig={tuple(sorted(tuple(sorted(z.items())) for z in r)) for r in rows}
 assert len(sig)==n
 return len(sig)
def run():
 out=[]
 for n in (5,20,100,1000,5000,10000):
  t=time.perf_counter();c,meta,base,H=make(n,887+n);g=(time.perf_counter()-t)*1000
  t=time.perf_counter();d,keys,L,R=discover(c,meta,H);a=(time.perf_counter()-t)*1000
  t=time.perf_counter();unique=audit(c,meta,base,H,d,keys,L,R);v=(time.perf_counter()-t)*1000
  if n<=5:
   for mask in range(1<<n):
    sub=([[z for j,z in enumerate(r) if not mask>>i&1 or j in d[i]] for i,r in enumerate(c[0])],c[1],[])
    assert (cp(sub,None)=='impossible')==(mask==(1<<n)-1)
  # Density is 1 by each operation using all 3 cumulative stock constraints, not time graph density.
  row=dict(n=n,unique_signatures=unique,options=sum(map(len,c[0])),constraints=len(c[1]),aggregate_rows=len(keys),rank=n,lhs=L,rhs=R,all_deletion_witnesses=n,discovery_ms=round(a,2),verification_ms=round(v,2),generation_ms=round(g,2),density_shared_stock=1.0)
  out.append(row);print(json.dumps(row),flush=True)
  (P/'r112-heterogeneous-results.json').write_text(json.dumps(out,indent=2))
if __name__=='__main__':run()
