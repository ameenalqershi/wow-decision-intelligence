import collections,random,time,itertools,json
from pathlib import Path
import numpy as np
from r121_learn import Library,learn,coefficients,generalize
from r120_bnb import dom,bits
from r120_propagation import canonical,Prop
from r113_weighted import check
from r108_diverse import verify
from r117_reduction import rank_mod
P=Path(__file__).parent
def make(n,m,seed):
 r=np.random.default_rng(seed);A=r.integers(1,25,size=(n,4,m),dtype=np.int64)
 A[:,0,:]=1
 # Each operation can select a low-load alternative; the other 3 alternatives have unrelated weights.
 b=(A[:,1:,:].mean(axis=1).sum(axis=0)*.45+n*.55).astype(int)
 c=canonical(([[{('r',k):int(v) for k,v in enumerate(z)} for z in a] for a in A],{('r',k):int(v) for k,v in enumerate(b)},[]))
 assert verify(c,[0]*n)
 return c,A
def run():
 out=[]
 for n,m in [(60,20),(120,50),(250,100),(1000,200)]:
  c,A=make(n,m,889+n);L=Library(c);full=dom(c);rng=random.Random(n);t=time.perf_counter();train=[]
  # Derive 24 distinct candidate restrictions using randomized operation orders and independently selected row.
  # Stop at the first overloaded prefix; each proof is then generalized to sets of alternatives.
  for j in range(24):
   k=rng.randrange(m);ids=list(range(n));rng.shuffle(ids);d=list(full);s=n
   for i in ids:
    a=[1,2,3];rng.shuffle(a);a=a[:rng.choice((1,2,3))];d[i]=sum(1<<v for v in a);s+=min(int(A[i,v,k]) for v in a)-1
    if s>list(c[1].values())[list(c[1]).index(('r',k))]:break
   idx=list(c[1]).index(('r',k));w={idx:1}
   if not check(c,[set(bits(v)) for v in d],w)[0]:continue
   g=generalize(c,tuple(d),w);assert g is not None;L.add(g,w);train.append(tuple(d))
  train_ms=(time.perf_counter()-t)*1000
  hit=independent=steps=0;tm=0
  for j,d in enumerate(train):
   for z in range(4):
    a=list(d)
    # unrelated restrictions on still-free operations; option restrictions on existing group may also narrow.
    for i in rng.sample(range(n),min(8,n)):
     a[i]=1<<rng.choice(bits(a[i]))
    a=tuple(a);t=time.perf_counter();h=L.hit(a);dd,log,k=L.propagate(a);tm+=(time.perf_counter()-t)*1000;assert L.replay(a,log,k)
    if h is not None:hit+=1
    if k is not None:
     g,w=L.rules[k];assert check(c,[set(bits(v)) for v in dd],w)[0];independent+=1
    steps+=len(log)
  # negative control: all-low witness is never rejected
  d=tuple(1 for _ in full);assert L.hit(d) is None
  # Capacity edits: replay proofs against the edited model; preserve only those still valid.
  # All capacities loose: every possible complete assignment fits, so every learned rule must become invalid.
  loose=(c[0],{k:sum(max(z.get(k,0) for z in row) for row in c[0]) for k in c[1]},[])
  tight=(c[0],{k:max(0,v-1) for k,v in c[1].items()},[])
  invalid=valid=0
  for j in L.active:
   g,w=L.rules[j];d=tuple(g.get(i,v) for i,v in enumerate(full));a=[set(bits(v)) for v in d]
   assert not check(loose,a,w)[0];invalid+=1
   assert check(tight,a,w)[0];valid+=1
  row=dict(n=n,resources=m,rank=rank_mod(A[:,1,:].T),density=1.0,unique_operation_signatures=len(set(map(tuple,A.reshape(n,-1)))),rules=len(L.active),rank_range=[min(len(L.rules[j][0]) for j in L.active),max(len(L.rules[j][0]) for j in L.active)],tests=4*len(train),direct_hits=hit,verified_conflicts=independent,steps=steps,relaxed_invalidated=invalid,tightened_retained=valid,train_ms=round(train_ms,2),lookup_ms=round(tm,2))
  out.append(row);print(json.dumps(row),flush=True);(P/'r121-dense-results.json').write_text(json.dumps(out,indent=2))
if __name__=='__main__':run()
