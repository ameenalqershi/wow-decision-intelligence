import json,time,random,itertools,math,resource
from fractions import Fraction as Q
from pathlib import Path
from ortools.sat.python import cp_model
P=Path(__file__).parent
def make(n,k,seed):
 r=random.Random(seed);hidden=[r.randrange(5) for _ in range(n)];order=list(range(n));r.shuffle(order)
 free=order[:k];piv=order[k:];eq=[]
 # Dense material/yield balance: all shared free lots affect every dependent quantity.
 for v in piv:
  a={u:Q(r.choice([-3,-2,-1,1,2,3]),r.choice([1,2,3])) for u in free}
  a[v]=Q(1);b=sum(c*hidden[u] for u,c in a.items());eq.append((a,b))
 # Additional signed cross-resource capacity constraints (integer lattice scaled quantities).
 ine=[]
 for _ in range(5):
  s=r.sample(range(n),max(2,n//2));a={u:r.choice([1,2,3]) for u in s};b=sum(c*hidden[u] for u,c in a.items())+r.randrange(3)
  ine.append((a,b))
 r.shuffle(eq);return eq,ine,hidden
def solve(n,eq,ine,cap=100000):
 t=time.perf_counter();basis={}
 # Sparse exact elimination, no float. Reverse symbolic substitution.
 for row,b in eq:
  a=dict(row);b=Q(b)
  while a:
   i=max(a);c=a[i]
   if i not in basis:
    basis[i]=({j:v/c for j,v in a.items() if j!=i},b/c);break
   r,z=basis[i];a.pop(i)
   for j,v in r.items():
    a[j]=a.get(j,Q(0))-c*v
    if not a[j]:del a[j]
   b-=c*z
  else:
   if b:return dict(status='inconsistent')
 free=[i for i in range(n) if i not in basis];k=len(free)
 if 5**k>cap:return dict(status='unknown',free=k,reason='integer_world_budget')
 idx={v:j for j,v in enumerate(free)};expr=[]
 for i in range(n):
  if i not in basis:expr.append((Q(0),tuple(Q(j==idx[i]) for j in range(k))));continue
  a,b=basis[i];const=b-sum(c*expr[j][0] for j,c in a.items())
  coeff=tuple(-sum(c*expr[j][1][u] for j,c in a.items()) for u in range(k));expr.append((const,coeff))
 # Certificate: affine forms satisfy every original equality coefficient-by-coefficient.
 for a,b in eq:
  assert sum(c*expr[j][0] for j,c in a.items())==b
  assert all(sum(c*expr[j][1][u] for j,c in a.items())==0 for u in range(k))
 # Exact integer lattice enumeration of free coordinates. Each original variable in [0,4].
 # Scale expressions to integer coefficients to accelerate.
 scaled=[]
 for c,a in expr:
  d=math.lcm(c.denominator,*(v.denominator for v in a));scaled.append((int(c*d),tuple(int(v*d) for v in a),d))
 poss=[set() for _ in range(n)];worlds=0;witness=None
 for z in itertools.product(range(5),repeat=k):
  x=[]
  for c,a,d in scaled:
   v=c+sum(i*j for i,j in zip(a,z))
   if v%d or not 0<=v//d<=4:break
   x.append(v//d)
  else:
   if not all(sum(c*x[j] for j,c in a.items())<=b for a,b in ine):continue
   worlds+=1;witness=x
   for i,v in enumerate(x):poss[i].add(v)
 if not worlds:return dict(status='inconsistent',free=k,ms=round((time.perf_counter()-t)*1000,2))
 assert all(sum(c*witness[i] for i,c in a.items())==b for a,b in eq)
 return dict(status='consistent',free=k,rank=len(basis),worlds=worlds,poss=poss,ms=round((time.perf_counter()-t)*1000,2))
def oracle(n,eq,ine):
 m=cp_model.CpModel();x=[m.new_int_var(0,4,'') for _ in range(n)]
 for a,b in eq:
  d=math.lcm(b.denominator,*(v.denominator for v in a.values()));m.add(sum(int(c*d)*x[i] for i,c in a.items())==int(b*d))
 for a,b in ine:m.add(sum(c*x[i] for i,c in a.items())<=b)
 s=cp_model.CpSolver();s.parameters.num_search_workers=1;s.parameters.max_time_in_seconds=2
 p=[set() for _ in x];calls=0
 for i in range(n):
  for v in range(5):
   q=m.new_bool_var('');m.add(x[i]==v).only_enforce_if(q);m.add_assumption(q);st=s.solve(m);calls+=1;m.clear_assumptions();m.add(q==0)
   assert st in (cp_model.OPTIMAL,cp_model.INFEASIBLE)
   if st==cp_model.OPTIMAL:p[i].add(v)
 return p,calls
def run():
 rows=[]
 for n,k in [(8,2),(20,3),(48,4),(96,4),(192,5)]:
  for seed in (41,67,89):
   eq,ine,h=make(n,k,seed);r=solve(n,eq,ine);assert r['status']=='consistent';p=r.pop('poss');assert all(v in p[i] for i,v in enumerate(h))
   ref,calls=oracle(n,eq,ine);assert p==ref
   a,b=eq[0];bad=solve(n,eq+[(a,b+1)],ine);assert bad['status']=='inconsistent'
   row=dict(n=n,equalities=len(eq),inequalities=len(ine),incidences=sum(len(a) for a,b in eq+ine),oracle_checks=calls,exact_match=True,certain=sum(len(x)==1 for x in p),**r);rows.append(row);print(json.dumps(row),flush=True)
 (P/'r106-rational-results.json').write_text(json.dumps(rows,indent=2))
if __name__=='__main__':run()
