import numpy as np,json,time,math,resource
from pathlib import Path
P=Path(__file__).parent
def sample(n,d,groups,seed,noise):
 rng=np.random.default_rng(seed)
 x=rng.integers(0,2,(n,d),dtype=np.uint8)
 for g in groups:
  x[:,g[-1]]=np.bitwise_xor.reduce(x[:,g[:-1]],axis=1)^(rng.random(n)<noise)
 bits=(1<<np.arange(d,dtype=np.int64));return x@bits
def spectrum(x,d):
 a=np.bincount(x,minlength=1<<d).astype(np.int64)
 for k in range(d):
  t=1<<k;b=a.reshape(-1,t*2);u=b[:,:t].copy();v=b[:,t:].copy();b[:,:t]=u+v;b[:,t:]=u-v
 return a/len(x)
def mask(g):return sum(1<<i for i in g)
def run(seed,noise,planted):
 d=20;n=100000;groups=[tuple(range(0,3)),tuple(range(3,7)),tuple(range(7,12)),tuple(range(12,20))] if planted else []
 masks=[mask(g) for g in groups];truth={0}
 for m in masks:truth|={t^m for t in list(truth)}
 truth.discard(0)
 st=time.perf_counter();a=spectrum(sample(n,d,groups,seed,noise),d);b=spectrum(sample(n,d,groups,seed+9999,noise),d)
 # For the specified synthetic null, all nonstructural parity means are zero.
 # Hoeffding + union bound over all nonempty masks for each sample.
 alpha=.005;t=math.sqrt(2*math.log(2*((1<<d)-1)/alpha)/n)
 hits=set(np.flatnonzero((np.abs(a)>=t)&(np.abs(b)>=t)&(a*b>0)).tolist());hits.discard(0)
 minimal={m for m in hits if not any(q!=m and q&m==q for q in hits)}
 pair=max(abs(a[m]) for m in range(1,1<<d) if m.bit_count()<=2)
 row=dict(seed=seed,noise=noise,planted=planted,variables=d,observations_per_split=n,tested_masks=(1<<d)-1,threshold=t,detected=len(hits),expected_nonzero=len(truth),false_discoveries=len(hits-truth),missed_nonzero=len(truth-hits),minimal_ranks=sorted(m.bit_count() for m in minimal),planted_minimal_recovered=len(minimal&set(masks)),max_train_single_pair=pair,elapsed_ms=round((time.perf_counter()-st)*1000,2),peak_rss_kib=resource.getrusage(resource.RUSAGE_SELF).ru_maxrss)
 assert not hits-truth
 print(json.dumps(row),flush=True);return row
if __name__=='__main__':
 rows=[run(77,.10,True),run(99,.25,True),run(123,.40,True),run(151,.0,False)]
 (P/'r101-statistical-results.json').write_text(json.dumps(rows,indent=2))
