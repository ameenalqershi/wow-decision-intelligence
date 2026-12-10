import random,collections,itertools,time,json,heapq
from pathlib import Path
from r127_industrial import make
from r120_bnb import dom,bits
from r129_column import pool
from r109_global import fingerprint
P=Path(__file__).parent
class Implicit:
 def __init__(self,c,d):
  self.c=c;self.d=d;rows,cap,nog=c;self.keys=list(cap);ix={k:i for i,k in enumerate(cap)};self.B=list(cap.values());self.local=collections.defaultdict(list);self.extra=collections.defaultdict(list)
  self.rows=[[{ix[k]:v for k,v in a.items()} for a in r] for r in rows]
  for cl in nog:
   ids={i//3 for i,a in cl}
   if len(ids)==1:self.local[next(iter(ids))].append(cl)
   else:
    k=len(self.B);self.B.append(len(cl)-1)
    for i,a in cl:
     for j in a:self.rows[i][j][k]=1
  self.n=len(rows)
 def price(self,w,K=1):
  assert len(w)==len(self.B) and all(v>=0 for v in w)
  out=[];visited=0;leaves=0;prunes=0
  for i in range(0,self.n,3):
   ids=list(range(i,min(i+3,self.n)));cl=self.local[i//3];opts=[];suffix=[0]*(len(ids)+1)
   for a in ids:
    o=sorted((sum(w[k]*v for k,v in self.rows[a][j].items()),j) for j in bits(self.d[a]));opts.append(o)
   for a in range(len(ids)-1,-1,-1):suffix[a]=suffix[a+1]+opts[a][0][0]
   h=[];p={};load=collections.Counter()
   def rec(depth,cost):
    nonlocal visited,leaves,prunes
    visited+=1
    if len(h)==K and cost+suffix[depth]>-h[0][0]:prunes+=1;return
    if depth==len(ids):
     leaves+=1;q=tuple(p[a] for a in ids);v=(-cost,tuple(-a for a in q))
     if len(h)<K:heapq.heappush(h,v)
     elif v>h[0]:heapq.heapreplace(h,v)
     return
    a=ids[depth]
    for z,j in opts[depth]:
     if len(h)==K and cost+z+suffix[depth+1]>-h[0][0]:prunes+=1;break
     p[a]=j
     if any(all(b in p and p[b] in s for b,s in g) for g in cl):continue
     u=self.rows[a][j]
     # Cross-job logical counts use nonnegative literal counts; pruning locally above cap is safe.
     if any(load[k]+v>self.B[k] for k,v in u.items()):continue
     load.update(u);rec(depth+1,cost+z);load.subtract(u)
    p.pop(a,None)
   rec(0,0);out.append(sorted((-v,tuple(-j for j in p)) for v,p in h))
  return out,dict(visited=visited,leaves=leaves,prunes=prunes)
def run():
 out=[]
 for n,seed in [(12,881),(60,1971),(250,2161),(1000,2911),(10000,11911)]:
  c,_,_=make(n,seed);d=dom(c);t=time.perf_counter();E=Implicit(c,d);prep=(time.perf_counter()-t)*1000
  rng=random.Random(seed);w=[rng.randrange(1,50) for _ in E.B];t=time.perf_counter();v,s=E.price(w,3);elapsed=(time.perf_counter()-t)*1000
  # Independent exhaustive enumerator for full original admissible combinations.
  # The old pool may retain cross clauses whose own group already violates; exclude them here.
  t=time.perf_counter();groups,cols,B,*_=pool(c,d);ref=[]
  for js in groups:
   a=sorted((sum(w[k]*v for k,v in cols[j][1].items()),cols[j][0]) for j in js if all(v<=B[k] for k,v in cols[j][1].items()))
   ref.append(a[:3])
  assert v==ref
  row=dict(n=n,seed=seed,model=fingerprint(c),groups=len(groups),full_combinations=len(cols),pricing_ms=round(elapsed,2),prep_ms=round(prep,2),reference_ms=round((time.perf_counter()-t)*1000,2),matches=len(groups),**s);out.append(row);print(row,flush=True);(P/'r130-implicit-results.json').write_text(json.dumps(out,indent=2))
if __name__=='__main__':run()
