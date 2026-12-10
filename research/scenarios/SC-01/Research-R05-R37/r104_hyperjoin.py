import json,time,random,itertools,collections,resource
from pathlib import Path
from fractions import Fraction as Q
from ortools.linear_solver import pywraplp
P=Path(__file__).parent
def tree(scopes):
 n=len(scopes);members=collections.defaultdict(list)
 for i,s in enumerate(scopes):
  for v in s:members[v].append(i)
 weights=collections.Counter()
 for owners in members.values():
  if len(owners)>128:raise ValueError('high incidence budget')
  for i,j in itertools.combinations(owners,2):weights[i,j]+=1
 par=list(range(n))
 def root(i):
  while par[i]!=i:par[i]=par[par[i]];i=par[i]
  return i
 adj=[[] for _ in scopes];total=0
 for (i,j),w in sorted(weights.items(),key=lambda a:-a[1]):
  a,b=root(i),root(j)
  if a!=b:par[a]=b;adj[i].append(j);adj[j].append(i);total+=w
 required=sum(len(a)-1 for a in members.values())
 if total!=required:return None
 return adj
def reduce(scopes,rows):
 t=time.perf_counter();adj=tree(scopes)
 if adj is None:return dict(status='cyclic')
 rows=[set(r) for r in rows];n=len(rows);parent=[-2]*n;order=[];roots=[];pos=[{v:j for j,v in enumerate(s)} for s in scopes]
 for i in range(n):
  if parent[i]!=-2:continue
  parent[i]=-1;roots.append(i);q=[i]
  for v in q:
   for u in adj[v]:
    if parent[u]==-2:parent[u]=v;q.append(u)
  order+=q
 def semi(i,j):
  s=sorted(set(scopes[i])&set(scopes[j]));a=[pos[i][v] for v in s];b=[pos[j][v] for v in s]
  support={tuple(r[k] for k in b) for r in rows[j]};rows[i]={r for r in rows[i] if tuple(r[k] for k in a) in support}
 for i in reversed(order):
  if parent[i]>=0:semi(parent[i],i)
 if any(not rows[i] for i in roots):return dict(status='inconsistent')
 for i in order:
  if parent[i]>=0:semi(i,parent[i])
 return dict(status='consistent',rows=rows,elapsed_ms=round((time.perf_counter()-t)*1000,2))
def brute(scopes,rows):
 v=sorted(set().union(*map(set,scopes)));out=[set() for _ in scopes]
 for a in itertools.product((0,1),repeat=len(v)):
  x=dict(zip(v,a));rs=[tuple(x[j] for j in s) for s in scopes]
  if all(r in a for r,a in zip(rs,rows)):
   for z,r in zip(out,rs):z.add(r)
 return out
def fractional(scopes,bag):
 # Compute LP candidate weights, then check exact rational primal/dual certificates.
 m=pywraplp.Solver.CreateSolver('GLOP');x=[m.NumVar(0,m.infinity(),'') for _ in scopes];r={}
 for v in bag:
  r[v]=m.Constraint(1,m.infinity())
  for i,s in enumerate(scopes):
   if v in s:r[v].SetCoefficient(x[i],1)
 o=m.Objective()
 for v in x:o.SetCoefficient(v,1)
 o.SetMinimization();assert m.Solve()==m.OPTIMAL
 a=[Q(v.solution_value()).limit_denominator(10000) for v in x];b={v:Q(c.dual_value()).limit_denominator(10000) for v,c in r.items()}
 assert min(a)>=0 and min(b.values())>=0
 assert all(sum(a[i] for i,s in enumerate(scopes) if v in s)>=1 for v in bag)
 assert all(sum(b[v] for v in s if v in b)<=1 for s in scopes)
 assert sum(a)==sum(b.values())
 return dict(cover=str(sum(a)),weights=[str(v) for v in a],dual_verified=True)
def run():
 rng=random.Random(871);checks=0;consistent=0
 for _ in range(160):
  s=[(0,1,2),(1,2,3),(2,3,4),(3,4,5)];a=[{t for t in itertools.product((0,1),repeat=3) if rng.random()<.7} for _ in s]
  b=brute(s,a);r=reduce(s,a);assert (r['status']=='consistent')==bool(b[0])
  if b[0]:assert r['rows']==b;consistent+=1
  checks+=1
 rows=[]
 for n,k in [(1000,10),(10000,20),(1000,100),(100,1000)]:
  # Adjacent hyperedges share one vertex, all other vertices unique.
  # Each row uses constant bits; alternating explicit unary relation pins the chain to 0.
  s=[tuple([i,i+1]+list(range(n+1+i*(k-2),n+1+(i+1)*(k-2)))) for i in range(n)]
  a=[{(0,)*k,(1,)*k} for _ in s];s.append((0,));a.append({(0,)})
  ix=list(range(len(s)));rng.shuffle(ix);s=[s[i] for i in ix];a=[a[i] for i in ix]
  r=reduce(s,a);assert r['status']=='consistent' and all(z=={(0,)*len(t)} for z,t in zip(r['rows'],s))
  row=dict(relations=n+1,arity=k,incidences=sum(map(len,s)),input_tuples=sum(map(len,a)),retained_tuples=sum(map(len,r['rows'])),elapsed_ms=r['elapsed_ms'],peak_rss_kib=resource.getrusage(resource.RUSAGE_SELF).ru_maxrss);rows.append(row);print(json.dumps(row),flush=True)
 cyclic=[(0,1),(1,2),(0,2)];assert tree(cyclic) is None
 # Triangle equality, equality, inequality: pairwise semijoin cannot see contradiction.
 a=[{(0,0),(1,1)},{(0,0),(1,1)},{(0,1),(1,0)}];assert not brute(cyclic,a)[0]
 cover=[fractional(cyclic,{0,1,2}),fractional([tuple(j for j in range(6) if j!=i) for i in range(6)],set(range(6)))]
 out=dict(brute_cases=checks,consistent=consistent,rows=rows,cyclic_rejected=True,fractional_certificates=cover)
 (P/'r104-hyperjoin-results.json').write_text(json.dumps(out,indent=2));print('AUDIT',json.dumps({k:v for k,v in out.items() if k!='rows'}),flush=True)
if __name__=='__main__':run()
