import random,time,json,itertools,collections
from pathlib import Path
from r113_weighted import make,cert,check,cp
from r108_diverse import verify
P=Path(__file__).parent
def shrink(c,d,w):
 rows,cap,nog=c;keys=list(cap);assert not nog
 coeff={keys[i]:v for i,v in w.items()}
 costs=[[sum(coeff.get(k,0)*v for k,v in z.items()) for z in r] for r in rows]
 base=sum(min(r) for r in costs);rhs=sum(cap[k]*a for k,a in coeff.items())
 inc=[min(r[j] for j in a)-min(r) for r,a in zip(costs,d)]
 order=sorted(range(len(d)),key=lambda i:-inc[i]);chosen=[];s=base
 for i in order:
  if inc[i]<=0:break
  s+=inc[i];chosen.append(i)
  if s>rhs:break
 if s<=rhs:return None
 g={i:frozenset(d[i]) for i in chosen}
 assert all(s-inc[i]<=rhs for i in chosen)
 dd=[g.get(i,set(range(len(r)))) for i,r in enumerate(rows)]
 assert check(c,dd,w)[0]
 return g
def subsumes(a,b):
 return a.keys()<=b.keys() and all(b[i]<=x for i,x in a.items())
def reduce(groups):
 # Sorted by scope cardinality, then most permissive predicates first.
 gs=sorted(groups,key=lambda g:(len(g),-sum(map(len,g.values()))));keep=[];inv=collections.defaultdict(list);empty=False;checks=0
 for g in gs:
  if empty:continue
  # Every possible subsumer must have an anchor within g.
  candidates=set(k for i in g for k in inv[i])
  hit=False
  for k in candidates:
   checks+=1
   if subsumes(keep[k],g):hit=True;break
  if hit:continue
  if not g:empty=True
  else:
   anchor=min(g,key=lambda i:len(inv[i]));inv[anchor].append(len(keep))
  keep.append(g)
 return keep,checks
def run():
 rng=random.Random(821);audit=0
 for t in range(120):
  n=7;g=[]
  for _ in range(30):
   q={i:frozenset(rng.sample(range(3),rng.randint(1,3))) for i in rng.sample(range(n),rng.randint(1,5))}
   g.append(q)
  a,_=reduce(g)
  # Independent truth table, all 2187 assignments.
  for p in itertools.product(range(3),repeat=n):
   assert any(all(p[i] in s for i,s in q.items()) for q in g)==any(all(p[i] in s for i,s in q.items()) for q in a)
  assert all(not subsumes(x,y) for i,x in enumerate(a) for j,y in enumerate(a) if i!=j)
  audit+=1
 out=[]
 for n,m in [(20,3),(100,5),(1000,8),(5000,12),(10000,12)]:
  c,d=make(n,m,321+n,'tight');z=cert(c,d,5)
  if not z:
   out.append(dict(n=n,status='unknown'));continue
  t=time.perf_counter();g=shrink(c,d,z[0]);assert g
  # Subset-minimal w.r.t. THIS certificate, not the complete model.
  rows=c[0];q=[g.get(i,set(range(len(r)))) for i,r in enumerate(rows)]
  assert check(c,q,z[0])[0]
  if n<=20:
   for i in g:
    a=q.copy();a[i]=set(range(len(rows[i])));assert not check(c,a,z[0])[0]
  row=dict(n=n,certificate_rank=len(g),original_rank=n,proof_resources=len(z[0]),ms=round((time.perf_counter()-t)*1000,2));out.append(row);print('GROUP',row,flush=True)
 # Densely overlapping arbitrary clauses: each group shares at least one of 32 common anchors.
 # Add supersets with narrower predicates; exact subset test should delete them, even if ranks differ.
 scales=[]
 for n,count in [(1000,1000),(10000,5000),(50000,12000)]:
  base=[]
  for i in range(count):
   ids=[i%32,32+i%(n-32)]+rng.sample(range(32,n),6)
   base.append({k:frozenset(rng.sample(range(5),rng.randint(1,4))) for k in ids})
  groups=base.copy()
  for g in base:
   for j in range(3):
    a={i:frozenset([min(v)]) if rng.random()<.5 else v for i,v in g.items()}
    for i in rng.sample(range(32,n),3):a.setdefault(i,frozenset([0]))
    groups.append(a)
  rng.shuffle(groups);t=time.perf_counter();keep,checks=reduce(groups);ms=(time.perf_counter()-t)*1000
  # Full check of planted redundant clauses using retained index.
  index=collections.defaultdict(list)
  for g in keep:
   index[min(g)].append(g)
  assert all(any(subsumes(k,g) for i in g for k in index[i]) for g in groups)
  row=dict(n=n,groups=len(groups),retained=len(keep),removed=len(groups)-len(keep),checks=checks,ms=round(ms,2));scales.append(row);print('SUBSUMPTION',row,flush=True)
 (P/'r113-reduction-results.json').write_text(json.dumps(dict(brute=audit,weighted=out,subsumption=scales),indent=2))
if __name__=='__main__':run()
