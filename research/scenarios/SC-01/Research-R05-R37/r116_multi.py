import itertools,collections,math,random,time,json,sys
from pathlib import Path
from ortools.sat.python import cp_model
from r115_decompose import feasible
P=Path(__file__).parent
sys.set_int_max_str_digits(100000)
class Limit(Exception):pass
def split(n,rows,targets):
 p=list(range(n))
 def root(i):
  while p[i]!=i:p[i]=p[p[i]];i=p[i]
  return i
 for k,(a,b) in enumerate(rows):
  if k in targets or not a:continue
  i=next(iter(a))
  for j in a:p[root(j)]=root(i)
 g=collections.defaultdict(list);rr=collections.defaultdict(list)
 for i in range(n):g[root(i)].append(i)
 for k,(a,b) in enumerate(rows):
  if k not in targets and a:rr[root(next(iter(a)))].append(k)
 return [(a,rr[k]) for k,a in g.items()]
def summary(n,rows,maxglobal=4):
 if any(b<0 or any(v<0 for v in a.values()) for a,b in rows):raise Limit('nonmonotone')
 order=sorted(range(len(rows)),key=lambda k:-len(rows[k][0]))
 for q in range(1,min(maxglobal,len(rows))+1):
  targets=set(order[:q]);groups=split(n,rows,targets)
  if max(len(a) for a,b in groups)<=8:break
 else:raise Limit('no_small_components')
 targets=sorted(targets);G=[rows[k][0] for k in targets];B=tuple(rows[k][1] for k in targets)
 w=[tuple(a.get(i,0) for a in G) for i in range(n)]
 W=tuple(max(v) for v in zip(*w));blocks=[];local_min=0
 for ids,rs in groups:
  k=len(ids);loads=[tuple(sum(w[i][j] for h,i in enumerate(ids) if x>>h&1) for j in range(q)) for x in range(1<<k)]
  F={x for x in range(1<<k) if all(sum(rows[r][0].get(i,0) for h,i in enumerate(ids) if x>>h&1)<=rows[r][1] for r in rs)}
  for x in range(1,1<<k):
   if x not in F and all((x&~(1<<j)) in F and all(a<=b for a,b in zip(loads[x&~(1<<j)],B)) for j in range(k) if x>>j&1):local_min+=1
  opts=[]
  for x in F:
   selected=[w[i] for j,i in enumerate(ids) if x>>j&1]
   mn=tuple(min(a[j] for a in selected) if selected else W[j] for j in range(q))
   add=[w[i] for j,i in enumerate(ids) if not x>>j&1 and x|1<<j in F]
   # Pareto minimal add vectors suffice for maximality.
   add=tuple(sorted(set(add)));add=tuple(a for a in add if not any(b!=a and all(u<=v for u,v in zip(b,a)) for b in add))
   opts.append((loads[x],mn,add))
  blocks.append(opts)
 return B,W,blocks,local_min,targets
def sparse(polys,U,L):
 z={(0,)*len(U):1}
 for p in polys:
  q=collections.defaultdict(int)
  for a,c in z.items():
   for b,d in p.items():
    v=tuple(i+j for i,j in zip(a,b))
    if all(x<=y for x,y in zip(v,U)):q[v]+=c*d
  z=q
 return sum(c for a,c in z.items() if all(x>=y for x,y in zip(a,L)))
def packed(polys,U,L,n,bitcap=24000000):
 if min(U)<0 or any(l>u for l,u in zip(L,U)):return 0
 if any(not p for p in polys):return 0
 m=len(U);W=[max((a[j] for p in polys for a in p),default=0) for j in range(m)]
 radix=[u+w+1 for u,w in zip(U,W)];stride=[math.prod(radix[:j]) for j in range(m)]
 # byte-aligned digits; max coefficient 2^n. Radix extra per axis avoids carry between degrees.
 width=((n+8)//8)*8;bits=width*math.prod(radix)
 if bits>bitcap:raise Limit('packed_bits')
 one=(1<<width)-1;mask=one
 for j,u in enumerate(U):
  jump=width*stride[j];mask*=((1<<(jump*(u+1)))-1)//((1<<jump)-1)
 acc=1
 for p in polys:
  val=0
  for a,c in p.items():
   if all(x<=y for x,y in zip(a,U)):val+=(acc*c)<<(width*sum(i*j for i,j in zip(a,stride)))
  acc=val&mask
  if not acc:return 0
 buf=acc.to_bytes((acc.bit_length()+7)//8,'little');step=width//8
 # Exact rectangular coefficient sum, byte slicing avoids repeated enormous shifts.
 return sum(int.from_bytes(buf[step*k:step*(k+1)],'little') for k in (sum(i*j for i,j in zip(a,stride)) for a in itertools.product(*(range(l,u+1) for l,u in zip(L,U)))))
def solve(n,rows,method='packed',seconds=12):
 t=time.perf_counter();B,W,blocks,local,targets=summary(n,rows);q=len(B);patterns=0;cache={};calls=0
 if math.prod(w+1 for w in W)>2000:raise Limit('pattern_budget')
 def calc(kind,pat,U,L):
  nonlocal calls
  if time.perf_counter()-t>seconds:raise Limit('time_budget')
  ps=[]
  for block in blocks:
   p=collections.Counter()
   for s,mn,add in block:
    if kind=='min' and any(e>v for e,v in zip(pat,mn)):continue
    if kind=='max' and any(all(a<=r for a,r in zip(v,pat)) for v in add):continue
    if all(a<=b for a,b in zip(s,U)):p[s]+=1
   if not p:return 0
   ps.append(p)
  calls+=1
  return packed(ps,U,L,n) if method=='packed' else sparse(ps,U,L)
 F=calc('all',(),B,(0,)*q);M=local;X=0
 for pat in itertools.product(*(range(w+1) for w in W)):
  if any(pat):
   U=tuple(b+e for b,e in zip(B,pat));L=tuple(b+e if e else 0 for b,e in zip(B,pat))
   M+=calc('min',pat,U,L)
  U=tuple(b-r for b,r in zip(B,pat));L=tuple(b-r if r<w else 0 for b,r,w in zip(B,pat,W))
  if min(U)>=0:X+=calc('max',pat,U,L)
  patterns+=1
 return (F,M,X),dict(global_rows=q,components=len(blocks),patterns=patterns,convolutions=calls,local_minimal=local,ms=round((time.perf_counter()-t)*1000,2))
def make(n,q,seed,size=5,zero=False):
 r=random.Random(seed);ids=list(range(n));r.shuffle(ids);rows=[]
 for i in range(0,n,size):
  block=ids[i:i+size]
  for _ in range(2):
   a={j:r.randrange(1,15) for j in block};rows.append((a,max(1,int(sum(a.values())*.65))))
 for k in range(q):
  a={i:(r.randrange(2,5) if i%q==k else r.randrange(int(not zero),2)) for i in range(n)}
  a={i:v for i,v in a.items() if v};rows.append((a,max(1,int(sum(a.values())*.26))))
 r.shuffle(rows);return rows
def brute(n,rows):
 F={x for x in range(1<<n) if feasible(rows,x)}
 M={x for x in range(1<<n) if x not in F and all(x&~(1<<i) in F for i in range(n) if x>>i&1)}
 X={x for x in F if all(x|1<<i not in F for i in range(n) if not x>>i&1)}
 return len(F),len(M),len(X)
def active(n,rows,targets):
 # For each separator row, find a full assignment satisfying every other row and violating it.
 out=[]
 for k in targets:
  m=cp_model.CpModel();x=[m.new_bool_var('') for _ in range(n)]
  for j,(a,b) in enumerate(rows):
   z=sum(v*x[i] for i,v in a.items());m.add(z>=b+1 if j==k else z<=b)
  s=cp_model.CpSolver();s.parameters.num_search_workers=1;s.parameters.max_time_in_seconds=.5
  st=s.solve(m)
  if st in (cp_model.OPTIMAL,cp_model.FEASIBLE):
   mask=sum(1<<i for i,v in enumerate(x) if s.value(v));assert not feasible([rows[k]],mask) and feasible([z for j,z in enumerate(rows) if j!=k],mask);out.append(k)
 return len(out)
def run():
 out=[];rng=random.Random(77);checks=0
 for seed in range(150):
  n=6+seed%5;q=2+seed%3;rows=make(n,q,881+seed,3,seed%2==0)
  # small discovery can need fewer separator rows; counts must still match brute.
  a,s=solve(n,rows);b,_=solve(n,rows,'sparse');assert a==b==brute(n,rows);checks+=1
 print('BRUTE',checks,flush=True)
 for q,n in [(2,24),(2,48),(2,80),(2,120),(2,200),(2,400),(3,24),(3,40),(3,60),(4,16),(4,24)]:
  rows=make(n,q,1791+n,5);t=time.perf_counter();row=dict(n=n,requested_global=q,rows=len(rows))
  try:
   a,s=solve(n,rows,seconds=8);B,W,_,_,ids=summary(n,rows);act=active(n,rows,ids)
   row.update(status='complete',active_global=act,**s,counts=[str(v) for v in a],capacity=B)
   if n<=24 and q<=3:
    b,_=solve(n,rows,'sparse',seconds=20);assert a==b;row['independent_sparse']=True
  except Limit as e:row.update(status='unknown',reason=str(e))
  row['elapsed_ms']=round((time.perf_counter()-t)*1000,2);out.append(row);print(json.dumps(row),flush=True);(P/'r116-multi-results.json').write_text(json.dumps(dict(brute=checks,rows=out),indent=2))
if __name__=='__main__':run()
