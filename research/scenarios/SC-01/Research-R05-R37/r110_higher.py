import itertools,collections,random,json,time,math
from pathlib import Path
from r108_diverse import verify,brute
from r109_global import cp
P=Path(__file__).parent
# Each option is a typed joint allocation, with machine-time, worker-time,
# tool-time, two material incidences, energy and supplier. Explicit time windows.
def make(n,rank,seed):
 rng=random.Random(seed);early_bins=[(m,t) for m in range(3) for t in range(2)]
 # Split rank-1 units across 6 early machine-time capacities.
 ec=[(rank-1)//6+int(j<(rank-1)%6) for j in range(6)]
 lc=[(n+5)//6]*6
 rows=[];meta=[];cap={}
 for shift,bins in [(0,ec),(1,lc)]:
  for j,(m,t) in enumerate(early_bins):
   h=t+2*shift;cap['machine',m,h]=bins[j]
   cap['worker',m,h]=bins[j];cap['tool',m,h]=bins[j]
  for t in range(2):cap['power',t+2*shift]=2*sum(bins[j] for j,(_,s) in enumerate(early_bins) if s==t)
 # Actual cumulative receipts at two periods, all operations consume both materials.
 for mat,q in [('A',2),('B',3)]:
  cap['stock',mat,0]=q*(rank-1);cap['stock',mat,1]=q*n
 # Supplier capacity shared across all operations, exactly tight.
 cap['supplier',0]=n
 for i in range(n):
  a=[];b=[]
  for shift in (0,1):
   for m,t in early_bins:
    h=t+2*shift
    z={('machine',m,h):1,('worker',m,h):1,('tool',m,h):1,('power',h):2,('stock','A',1):2,('stock','B',1):3,('supplier',0):1}
    if shift==0:z.update({('stock','A',0):2,('stock','B',0):3})
    a.append(z);b.append((shift,m,t))
  ix=list(range(12));rng.shuffle(ix);rows.append([a[j] for j in ix]);meta.append([b[j] for j in ix])
 # For the nontrivial energetic certificate, do not rely on the separate stock rows.
 # They are deliberately given slack in this fixture.
 cap['stock','A',0]=2*n;cap['stock','B',0]=3*n
 return (rows,cap,[]),meta,ec,lc
def restrict(c,meta,forced):
 return [set(j for j,(shift,m,t) in enumerate(r) if i not in forced or shift==0) for i,r in enumerate(meta)]
def cut(c,d,keys):
 rows,cap,nog=c
 # nonnegative aggregation of time and resource rows.
 rhs=sum(cap[k] for k in keys)
 low=[min(sum(z.get(k,0) for k in keys) for z in (rows[i][j] for j in a)) for i,a in enumerate(d)]
 return sum(low),rhs
def check(c,d,keys,claimed):
 rows,cap,nog=c
 if len(set(keys))!=len(keys) or not keys or any(k not in cap for k in keys) or any(not a for a in d):return False
 K=set(keys);total=0
 for i,allowed in enumerate(d):
  if any(not 0<=j<len(rows[i]) for j in allowed):return False
  total+=min(sum(v for k,v in rows[i][j].items() if k in K) for j in allowed)
 limit=sum(cap[k] for k in K)
 return (total,limit)==tuple(claimed) and total>limit
def construct(c,meta,forced,ec,lc):
 n=len(meta);e=[(0,m,t) for j,(m,t) in enumerate(itertools.product(range(3),range(2))) for _ in range(ec[j])]
 l=[(1,m,t) for j,(m,t) in enumerate(itertools.product(range(3),range(2))) for _ in range(lc[j])]
 if len(forced)>len(e) or n-len(forced)>len(l):return None
 p=[None]*n
 for i,x in zip(sorted(forced),e):p[i]=meta[i].index(x)
 for i,x in zip((i for i in range(n) if i not in forced),l):p[i]=meta[i].index(x)
 assert verify(c,p);return p
def audit():
 out=[]
 for rank,n in [(3,3),(4,4),(5,5),(8,20),(16,100),(50,500),(100,1000),(1000,5000),(10000,10000)]:
  c,meta,ec,lc=make(n,rank,311);F=set(range(rank));d=restrict(c,meta,F)
  keys=[('machine',m,t) for m in range(3) for t in range(2)]
  t=time.perf_counter();proof=cut(c,d,keys);assert check(c,d,keys,proof)
  ms=(time.perf_counter()-t)*1000
  # Each individual capacity relaxation is feasible: zero mandatory load for each bin.
  assert all(cut(c,d,[k])[0]<=c[1][k] for k in keys)
  # Even every 2-bin projection is feasible for ranks with positive capacity in at least three bins.
  # The complete certificate relies on all available early bins, not pairwise test.
  # Verify minimality by witnesses for every single removal at small sizes, sampled larger.
  omissions=list(F) if n<=100 else sorted({0,rank-1,rank//2,*random.Random(n).sample(sorted(F),min(rank,12))})
  for i in omissions:assert construct(c,meta,F-{i},ec,lc) is not None
  # Constructive analytic proof for ALL omissions: all operations have identical 12 choices,
  # and rank-1 early slots plus at least n late slots. Verify exact symmetry of incidences.
  ref={x:tuple(sorted(z.items())) for x,z in zip(meta[0],c[0][0])}
  assert all({x:tuple(sorted(z.items())) for x,z in zip(m,r)}==ref for m,r in zip(meta,c[0]))
  assert sum(ec)==rank-1 and sum(lc)>=n
  if rank<=5:
   # Exhaustively test every subset of the forced predicate. Independent CP model over actual options.
   from ortools.sat.python import cp_model
   for r in range(rank+1):
    for subset in itertools.combinations(F,r):
     dd=restrict(c,meta,set(subset));sub=([[row[j] for j in sorted(a)] for row,a in zip(c[0],dd)],c[1],[])
     assert (cp(sub,None)=='impossible')==(r==rank)
  assert not check(c,restrict(c,meta,F-{0}),keys,proof)
  row=dict(n=n,rank=rank,options=12*n,forced_predicate_count=rank,cut_rows=len(keys),lhs=proof[0],rhs=proof[1],verified_omissions=len(omissions),all_proper_subsets_proved_feasible=True,certificate_ms=round(ms,2));out.append(row);print(json.dumps(row),flush=True)
 (P/'r110-higher-order-results.json').write_text(json.dumps(out,indent=2))
if __name__=='__main__':audit()
