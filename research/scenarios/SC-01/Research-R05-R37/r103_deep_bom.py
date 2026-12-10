import json,time,random,collections,resource
from fractions import Fraction
from pathlib import Path
P=Path(__file__).parent
def make(depth,width,seed):
 rng=random.Random(seed);adj={}
 for layer in range(depth):
  for i in range(width):
   a=layer*width+i
   # two distinct child assemblies, shared subassemblies, exact fractional usage
   b=(layer+1)*width+i;c=(layer+1)*width+(i+1)%width
   adj[a]=[(b,Fraction(rng.randrange(1,5),rng.randrange(1,4))),(c,Fraction(rng.randrange(1,5),rng.randrange(1,4)))]
 return adj
def expand(adj,root):
 # Memoized exact rational aggregate; cycle detection separate from result.
 memo={};active=set()
 def go(i):
  if i in active:raise ValueError('cycle')
  if i in memo:return memo[i]
  if i not in adj:return {i:Fraction(1)}
  active.add(i);out=collections.defaultdict(Fraction)
  for j,q in adj[i]:
   if q<=0:raise ValueError('quantity')
   for leaf,c in go(j).items():out[leaf]+=q*c
  active.remove(i);memo[i]=dict(out);return memo[i]
 return go(root)
def independent(adj,root):
 # Forward propagation on the explicit layered DAG, independent from recursive expansion.
 ids=sorted(set(adj)|{b for r in adj.values() for b,q in r});a=collections.defaultdict(Fraction);a[root]=Fraction(1)
 for i in ids:
  if i not in adj:continue
  for j,q in adj[i]:assert j>i;a[j]+=a[i]*q
 return {i:q for i,q in a.items() if i not in adj and q}
def run():
 rows=[]
 for depth,width in [(4,4),(10,8),(25,12),(50,16),(100,24)]:
  adj=make(depth,width,701);t=time.perf_counter();out=expand(adj,0);ms=(time.perf_counter()-t)*1000
  assert out==independent(adj,0)
  # Negative variants: introduce reachable cycle, negative quantity.
  for typ in ('cycle','quantity'):
   bad={k:v.copy() for k,v in adj.items()}
   if typ=='cycle':bad[depth*width]=[(0,Fraction(1))]
   else:bad[0][0]=(bad[0][0][0],Fraction(-1))
   try:expand(bad,0);raise AssertionError('invalid accepted')
   except ValueError as e:assert str(e)==typ
  row=dict(depth=depth,assembly_nodes=len(adj),bom_lines=sum(map(len,adj.values())),potential_root_leaf_paths=str(2**depth),distinct_leaves=len(out),exact_quantity_match=True,elapsed_ms=round(ms,2))
  rows.append(row);print(json.dumps(row),flush=True)
 (P/'r103-deep-bom.json').write_text(json.dumps(rows,indent=2))
if __name__=='__main__':run()
