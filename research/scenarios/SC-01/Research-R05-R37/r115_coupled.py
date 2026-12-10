import random,time,json,itertools,collections,math,sys
from pathlib import Path
from r115_decompose import components,feasible
P=Path(__file__).parent
sys.set_int_max_str_digits(100000)
class Limit(Exception):pass
def make(n,seed,size=6):
 r=random.Random(seed);ids=list(range(n));r.shuffle(ids);rows=[];g={i:r.randrange(1,7) for i in range(n)}
 for j in range(0,n,size):
  block=ids[j:j+size]
  for k in range(2):
   a={i:r.randrange(1,16) for i in block};rows.append((a,max(1,int(sum(a.values())*.6))))
 rows.append((g,int(sum(g.values())*.26)));r.shuffle(rows)
 return rows
def summary(n,rows):
 target=max(range(len(rows)),key=lambda j:len(rows[j][0]));g,B=rows[target];groups=components(n,rows,target)
 if len(g)!=n or any(v<=0 for v in g.values()) or B<0 or any(len(ids)>12 for ids,rs in groups):raise Limit('structure')
 W=max(g.values());blocks=[];local_min=0;maximum=0
 for ids,rs in groups:
  m=len(ids);loads=[sum(g[i] for j,i in enumerate(ids) if x>>j&1) for x in range(1<<m)]
  ff={x for x in range(1<<m) if all(sum(rows[k][0].get(i,0) for j,i in enumerate(ids) if x>>j&1)<=rows[k][1] for k in rs)}
  assert 0 in ff
  maximum+=max(loads[x] for x in ff)
  # Local minimal false masks can also be global minimal iff every immediate deletion meets shared capacity.
  for x in range(1,1<<m):
   if x in ff:continue
   if all((x&~(1<<j)) in ff and loads[x&~(1<<j)]<=B for j in range(m) if x>>j&1):local_min+=1
  allpoly=collections.Counter();mins=[collections.Counter() for _ in range(W+1)];maxs=[collections.Counter() for _ in range(W+1)]
  for x in ff:
   s=loads[x];allpoly[s]+=1
   # for globally minimal infeasible with excess e, every selected item must release >= e.
   a=min((g[i] for j,i in enumerate(ids) if x>>j&1),default=W)
   for e in range(1,a+1):mins[e][s]+=1
   # for globally maximal feasible with residual r, no locally allowed addition can fit.
   b=min((g[i] for j,i in enumerate(ids) if not x>>j&1 and x|1<<j in ff),default=W+1)
   for r in range(b):maxs[r][s]+=1
  blocks.append((allpoly,mins,maxs))
 return B,W,blocks,local_min,maximum
def product(polys,limit,n):
 # Exact packed polynomial multiplication, digit base 2^(n+1).
 # Coefficients count distinct subsets and are <=2^n, so no carry into neighbouring degrees.
 width=n+1
 if (limit+1)*width>50000000:raise Limit('packed_bit_budget')
 mask=(1<<((limit+1)*width))-1
 acc=1
 for p in polys:
  x=0
  for j,c in p.items():
   if j<=limit:x+=((acc*c)<<(j*width))
  acc=x&mask
  if not acc:break
 return acc,width
def digit(x,w,k):return (x>>(w*k))&((1<<w)-1) if k>=0 else 0
def total(x,w,hi):
 # decode through byte-aligned chunks if width not aligned; low sizes only.
 return sum(digit(x,w,i) for i in range(hi+1))
def solve(n,rows,reference=False):
 B,W,blocks,local_min,maxload=summary(n,rows);t=time.perf_counter()
 # all feasible masks
 a,w=product([x[0] for x in blocks],B,n);F=total(a,w,B)
 # local constraints violated: minimal set lies entirely in one component.
 M=local_min
 for e in range(1,W+1):
  a,w=product([x[1][e] for x in blocks],B+e,n);M+=digit(a,w,B+e)
 # global feasible and no addition possible: residual below W gets specific local filters;
 # residual >= W requires every component already locally maximal.
 X=0
 for r in range(min(B,W-1)+1):
  a,w=product([x[2][r] for x in blocks],B-r,n);X+=digit(a,w,B-r)
 if B>=W:
  a,w=product([x[2][W] for x in blocks],B-W,n);X+=total(a,w,B-W)
 if reference:
  # independent sparse polynomial convolution for every family.
  def dp(polys,limit):
   z={0:1}
   for p in polys:
    q=collections.defaultdict(int)
    for i,v in z.items():
     for j,u in p.items():
      if i+j<=limit:q[i+j]+=v*u
    z=q
   return z
  assert F==sum(dp([x[0] for x in blocks],B).values())
  assert M==local_min+sum(dp([x[1][e] for x in blocks],B+e).get(B+e,0) for e in range(1,W+1))
  assert X==sum(dp([x[2][r] for x in blocks],B-r).get(B-r,0) for r in range(min(B,W-1)+1))+(sum(dp([x[2][W] for x in blocks],B-W).values()) if B>=W else 0)
 return (F,M,X),dict(components=len(blocks),global_capacity=B,local_max_load=maxload,global_nonredundant=maxload>B,local_minimal=local_min,ms=round((time.perf_counter()-t)*1000,2))
def brute(n,rows):
 f={x for x in range(1<<n) if feasible(rows,x)}
 m={x for x in range(1<<n) if x not in f and all(x&~(1<<i) in f for i in range(n) if x>>i&1)}
 a={x for x in f if all(x|1<<i not in f for i in range(n) if not x>>i&1)}
 return len(f),len(m),len(a)
def run():
 for seed in range(100):
  n=6+seed%5;r=make(n,771+seed,3);a,_=solve(n,r,True);assert a==brute(n,r)
 print('BRUTE 100',flush=True)
 out=[]
 for n in (12,24,80,400,800,1600):
  rows=make(n,1731+n);t=time.perf_counter();a,stats=solve(n,rows,n<=80);elapsed=(time.perf_counter()-t)*1000
  assert stats['global_nonredundant']
  if n==12:assert a==brute(n,rows)
  sig=[[] for _ in range(n)]
  for j,(w,b) in enumerate(rows):
   for i,v in w.items():sig[i].append((j,v))
  row=dict(n=n,unique=len(set(map(tuple,sig))),constraints=len(rows),density=1.0,feasible_digits=len(str(a[0])),minimal_digits=len(str(a[1])),maximal_digits=len(str(a[2])),feasible_prefix=str(a[0])[:12],minimal_prefix=str(a[1])[:12],maximal_prefix=str(a[2])[:12],independent_dp=n<=80,total_ms=round(elapsed,2),**stats)
  out.append(row);print(json.dumps(row),flush=True);(P/'r115-coupled-results.json').write_text(json.dumps(dict(brute=100,rows=out),indent=2))
if __name__=='__main__':run()
