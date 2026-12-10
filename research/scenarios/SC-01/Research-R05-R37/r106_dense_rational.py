import json,time,random,collections,itertools,math
from pathlib import Path
from fractions import Fraction as Q
from r106_rational import solve,oracle
P=Path(__file__).parent
def run():
 rows=[]
 for n,k in [(12,3),(24,4),(48,4),(96,5)]:
  rng=random.Random(501+n);ids=list(range(n));rng.shuffle(ids);free=ids[:k];piv=ids[k:]
  base=[]
  for i,v in enumerate(piv):
   # Explicit fractional coefficient (scaled quantity), with free quantities 0..4.
   j=free[i%k];a={v:Q(1),j:Q(1 if i%2 else -1)};b=Q(4 if i%2 else 0);base.append((a,b))
  # Dense equivalent system via invertible I+J row transformation; every row mixes all base equations.
  agg=collections.defaultdict(Q);rhs=Q(0)
  for a,b in base:
   for j,x in a.items():agg[j]+=x
   rhs+=b
  eq=[]
  for i,(a,b) in enumerate(base):
   z=dict(agg)
   for j,c in a.items():z[j]+=c
   z={j:c*Q(1,3) for j,c in z.items() if c}
   eq.append((z,(rhs+b)/3))
  # A coupled inequality on all independent batch choices, ensuring nontrivial multiple worlds.
  ine=[({j:1 for j in free},2*k)]
  r=solve(n,eq,ine);assert r['status']=='consistent';p=r.pop('poss')
  # independent reference from original untransformed equations and exact count.
  expected=[set() for _ in range(n)];count=0
  for a in itertools.product(range(5),repeat=k):
   if sum(a)>2*k:continue
   x=[0]*n
   for j,v in zip(free,a):x[j]=v
   for i,v in enumerate(piv):x[v]=4-a[i%k] if i%2 else a[i%k]
   for j,v in enumerate(x):expected[j].add(v)
   count+=1
  assert count==r['worlds'] and expected==p
  if n<=24:
   p2,calls=oracle(n,eq,ine);assert p2==p
  else:calls=0
  row=dict(n=n,rank=r['rank'],free=k,worlds=count,matrix_density=round(sum(len(a) for a,b in eq)/(len(eq)*n),4),exact_match=True,cp_checks=calls,ms=r['ms'],certain=sum(len(x)==1 for x in p));rows.append(row);print(json.dumps(row),flush=True)
 (P/'r106-dense-rational.json').write_text(json.dumps(rows,indent=2))
if __name__=='__main__':run()
