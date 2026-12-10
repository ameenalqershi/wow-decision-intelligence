import json,time,random,resource
from pathlib import Path
from r106_dense import gen
from r106_adaptive import sequential_witness,assignment
from r106_trades import trades
P=Path(__file__).parent
def diverse(o,c,m,k,seed,reverse):
 rng=random.Random(seed);ix=list(range(len(o)));rng.shuffle(ix);a=assignment([sorted({r[int(reverse)] for r in o[i]},key=lambda _:rng.random()) for i in ix],c[m:] if reverse else c[:m])
 if a is None:return None
 b=assignment([sorted({r[1-int(reverse)] for r in o[i] if r[int(reverse)]==a[j]},key=lambda _:rng.random()) for j,i in enumerate(ix)],c[:m] if reverse else c[m:])
 if b is None:return None
 base=[None]*len(o)
 for j,i in enumerate(ix):base[i]=(b[j],a[j]) if reverse else (a[j],b[j])
 return base
def run():
 rows=[]
 for n,m,k in [(60,8,6),(200,10,8),(1000,20,12),(5000,20,8)]:
  t=time.perf_counter();o,c,m,k=gen(n,m,k,101);p=set();total=sum(map(len,o));hist=[]
  for j in range(4):
   b=sequential_witness(o,c,m,k) if j==0 else diverse(o,c,m,k,79+j,bool(j%2))
   if b is None:hist.append(dict(trial=j,status='no_witness'));continue
   r=trades(o,c,m,k,b);prev=len(p);p|=r['support'];hist.append(dict(trial=j,new=len(p)-prev,covered=len(p),unresolved=total-len(p),ms=r['ms']))
   if len(p)==total:break
  q=dict(n=n,total=total,certified=len(p),unresolved=total-len(p),trials=hist,ms=round((time.perf_counter()-t)*1000,2),peak_rss_kib=resource.getrusage(resource.RUSAGE_SELF).ru_maxrss)
  rows.append(q);print(json.dumps(q),flush=True);(P/'r106-diverse-results.json').write_text(json.dumps(rows,indent=2))
if __name__=='__main__':run()
