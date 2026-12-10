import json,time,collections,random,itertools,copy
from pathlib import Path
from r125_cg import solve,replay,expanded
from r122_bank import make,queries
from r120_bnb import dom,bits
from r108_diverse import verify
from r113_weighted import check
from r109_global import fingerprint
P=Path(__file__).parent
def rebind(c,d,z):
 # Original multipliers and offsets are retained. Reconstruct the rounded cuts
 # on the expanded domain; never assume that an old certificate stays valid.
 q=dict(z,domain=tuple(d))
 return q if replay(c,d,q) else None
def widen(c,d,z):
 full=dom(c);a=list(d);z0=z
 for i,v in enumerate(a):
  for j in bits(full[i]&~v):
   b=a.copy();b[i]|=1<<j;q=rebind(c,b,z0)
   if q:a=b;z0=q
 return tuple(a),z0
def run():
 totals=collections.Counter();out=[]
 for seed in range(36):
  c=make(5+seed%2,5,2811+seed,0.0);rules=[]
  for d in queries(c,2911+seed,8):
   st,z,_=solve(c,d,.25,maxcuts=12)
   if st!='impossible':continue
   assert replay(c,d,z);a,q=widen(c,d,z);assert replay(c,a,q)
   assert all(v&w==v for v,w in zip(d,a));assert not any(verify(c,p) for p in itertools.product(*(bits(v) for v in a)))
   totals['learned']+=1;totals['widened']+=a!=d;totals['rank_before']+=sum(v!=w for v,w in zip(d,dom(c)));totals['rank_after']+=sum(v!=w for v,w in zip(a,dom(c)))
   rules.append((a,q))
  for d in queries(c,3911+seed,12):
   totals['heldout']+=1
   hits=[(a,z) for a,z in rules if all(v&w==v for v,w in zip(d,a))]
   if hits:
    assert all(rebind(c,d,z) is not None for a,z in hits)
    assert not any(verify(c,p) for p in itertools.product(*(bits(v) for v in d)))
    totals['hits']+=1
 print('LEARNING',dict(totals),flush=True);(P/'r125-learning-results.json').write_text(json.dumps(dict(small_models=36,totals=dict(totals)),indent=2))
 for r in json.load(open(P/'r125-lns-results.json')):
  n,m=r['n'],r['resources'];c=make(n,m,791+n,0.0)
  if n>=1000:continue
  for e in r['queries']:
   if e['path']!='unknown':continue
   d=tuple(e['domain']);t=time.perf_counter();st,z,k=solve(c,d,1.6,maxcuts=20)
   if st=='impossible':assert replay(c,d,z)
   elif st=='possible':assert verify(c,z) and all(a>>j&1 for a,j in zip(d,z))
   a=dict(n=n,query=e['query'],domain=d,status=st,rounds=k,ms=round((time.perf_counter()-t)*1000,2),evidence=z);out.append(a);print('RESIDUAL',n,e['query'],st,k,a['ms'],flush=True);(P/'r125-cg-residual-results.json').write_text(json.dumps(out,indent=2))
if __name__=='__main__':run()
