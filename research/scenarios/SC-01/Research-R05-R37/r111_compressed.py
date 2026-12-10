import json,math,itertools,random,time,collections,sys
from pathlib import Path
from r108_diverse import verify
P=Path(__file__).parent
sys.set_int_max_str_digits(100000)
def feasible(x,w,b):
 return all(sum(xj*v for xj,v in zip(x,row))<=c for row,c in zip(w,b))
def boundary(x,s,w,b):
 ok=feasible(x,w,b)
 if ok:return 'maximal' if all(x[i]==s[i] or not feasible(tuple(v+(j==i) for j,v in enumerate(x)),w,b) for i in range(len(s))) else None
 return 'minimal' if all(x[i]==0 or feasible(tuple(v-(j==i) for j,v in enumerate(x)),w,b) for i in range(len(s))) else None
def compress(rows,cap):
 # Each binary choice is a complete allocation: selected uses nonnegative extra resources.
 # Discover equivalence of full coefficient vectors, not semantic entity types.
 keys=sorted(cap);g=collections.defaultdict(list);baseline=[0]*len(keys)
 for i,row in enumerate(rows):
  assert len(row)==2
  a,b=[[r.get(k,0) for k in keys] for r in row]
  delta=tuple(v-u for u,v in zip(a,b));assert min(delta)>=0
  for j,v in enumerate(a):baseline[j]+=v
  g[delta].append(i)
 sig=sorted(g);s=[len(g[v]) for v in sig];w=[tuple(v[j] for v in sig) for j in range(len(keys))];b=[cap[k]-baseline[j] for j,k in enumerate(keys)]
 return sig,s,w,b,g
def general(s,w,b,budget=2000000):
 if min(b)<0:return [(0,)*len(s)],[]
 # Any minimal infeasible vector is no larger than one beyond an individually saturating value.
 bounds=[min([s[i]]+[c//row[i]+1 for row,c in zip(w,b) if row[i]]) for i in range(len(s))]
 if math.prod(v+1 for v in bounds)>budget:return None
 mn=[];mx=[]
 for x in itertools.product(*(range(v+1) for v in bounds)):
  k=boundary(x,s,w,b)
  if k=='minimal':mn.append(x)
  if k=='maximal':mx.append(x)
 return mn,mx
def two(s,a,b):
 # Exact complete frontier for X-only, Y-shared, Z-only memberships.
 # Any minimal forbidden vector violates at least one inequality; all positive
 # components must contribute to that inequality, and excess must be exactly 1.
 w=[(1,1,0),(0,1,1)];caps=[a,b];cand=set()
 for y in range(min(s[1],a+1)+1):
  x=a+1-y
  if 0<=x<=s[0]:cand.add((x,y,0))
 for y in range(min(s[1],b+1)+1):
  z=b+1-y
  if 0<=z<=s[2]:cand.add((0,y,z))
 mn=[x for x in sorted(cand) if boundary(x,s,w,caps)=='minimal']
 # A maximal feasible vector must saturate X and Z given Y.
 mx=[]
 for y in range(min(s[1],a,b)+1):
  x=(min(s[0],a-y),y,min(s[2],b-y))
  if boundary(x,s,w,caps)=='maximal':mx.append(x)
 return mn,mx
def counts(s,rs):
 # Count distinct labelled subsets, no enumeration of the exponentially many subsets.
 tables=[]
 for n in s:
  a=[1]
  for i in range(1,n+1):a.append(a[-1]*(n-i+1)//i)
  tables.append(a)
 return sum(math.prod(tables[i][v] for i,v in enumerate(x)) for x in rs)
def make(s,seed):
 # Shared machine/worker shift quotas, optional early vs late, all operations consume a common total order unit.
 sig=[(1,0),(1,1),(0,1)];rows=[]
 for m,typ in zip(s,sig):
  for i in range(m):
   rows.append([{'total':1},{'total':1,'early_machine':typ[0],'early_worker':typ[1]}])
 random.Random(seed).shuffle(rows)
 return rows,{'total':sum(s),'early_machine':int(sum(s)*.28),'early_worker':int(sum(s)*.31)},[]
def run():
 r=random.Random(455);checks=0
 for _ in range(300):
  s=[r.randrange(1,8) for i in range(3)];a,b=[r.randrange(0,14) for i in range(2)]
  t=two(s,a,b);u=general(s,[(1,1,0),(0,1,1)],[a,b]);assert set(t[0])==set(u[0]) and set(t[1])==set(u[1]);checks+=1
 # independent labelled exhaustive tests with varied weighted memberships and 3+ quotas
 brute=0
 for _ in range(120):
  s=[r.randrange(1,4) for i in range(3)];w=[tuple(r.randrange(3) for i in s) for j in range(3)];b=[r.randrange(0,8) for j in w]
  mn,mx=general(s,w,b);ids=[i for i,n in enumerate(s) for j in range(n)];fm=set()
  for mask in range(1<<len(ids)):
   x=tuple(sum(mask>>j&1 for j,v in enumerate(ids) if v==i) for i in range(3))
   if feasible(x,w,b):fm.add(mask)
  mini=[m for m in range(1<<len(ids)) if m not in fm and all(m&~(1<<i) in fm for i in range(len(ids)) if m>>i&1)]
  maxi=[m for m in fm if all(m|1<<i not in fm for i in range(len(ids)) if not m>>i&1)]
  assert counts(s,mn)==len(mini) and counts(s,mx)==len(maxi);brute+=1
 out=[]
 for n in (30,300,3000,10000):
  s=[n//3,n//3,n-2*(n//3)];c=make(s,99);t=time.perf_counter();sig,ss,w,b,g=compress(c[0],c[1])
  # reorder signature classes by resource membership; total row has zero delta.
  idx=[next(i for i,q in enumerate(sig) if q[:2]==z) for z in [(1,0),(1,1),(0,1)]]
  sizes=[ss[i] for i in idx];a,c2=b[:2];assert sizes==s
  mn,mx=two(sizes,a,c2)
  if n==30:
   v=general(sizes,[(1,1,0),(0,1,1)],[a,c2]);assert set(mn)==set(v[0]) and set(mx)==set(v[1])
  for q in mn:assert boundary(q,sizes,[(1,1,0),(0,1,1)],[a,c2])=='minimal'
  for q in mx:assert boundary(q,sizes,[(1,1,0),(0,1,1)],[a,c2])=='maximal'
  cm,cx=counts(sizes,mn),counts(sizes,mx)
  # replay actual selected/late allocation for sample count vectors and every one-member boundary neighbour.
  groups=[g[sig[i]] for i in idx]
  def plan(q):
   p=[0]*n
   for a,k in zip(groups,q):
    for j in a[:k]:p[j]=1
   return p
  for q in random.Random(n).sample(mn,min(8,len(mn))):
   assert not verify(c,plan(q))
   for i,v in enumerate(q):
    if v:assert verify(c,plan(tuple(x-(i==j) for j,x in enumerate(q))))
  for q in random.Random(n+1).sample(mx,min(8,len(mx))):
   assert verify(c,plan(q))
   for i,v in enumerate(q):
    if v<sizes[i]:assert not verify(c,plan(tuple(x+(i==j) for j,x in enumerate(q))))
  row=dict(n=n,classes=len(sig),density=1.,minimal_patterns=len(mn),maximal_patterns=len(mx),min_conflict_rank=min(map(sum,mn)),max_conflict_rank=max(map(sum,mn)),max_feasible_rank=max(map(sum,mx)),minimal_count_digits=len(str(cm)),maximal_count_digits=len(str(cx)),minimal_count_prefix=str(cm)[:12],maximal_count_prefix=str(cx)[:12],ms=round((time.perf_counter()-t)*1000,2))
  out.append(row);print(json.dumps(row),flush=True)
  (P/'r111-compressed-results.json').write_text(json.dumps(dict(rows=out,analytic_crosschecks=checks,weighted_brute=brute),indent=2))
if __name__=='__main__':run()
