import collections,math,itertools,random,json,time
from pathlib import Path
import numpy as np
from r120_bnb import Engine,dom,bits,volume,exact,random_dense
from r120_propagation import canonical
from r108_diverse import gen,PROFILES,verify
P=Path(__file__).parent
def packed_count(v,B,T):
 if B<0:return 0
 S=sum(max(a) for a in v)
 if S<=B:return T
 width=T.bit_length();mask=(1<<((B+1)*width))-1;digit=(1<<width)-1
 if (B+1)*width>48000000:raise MemoryError('packed budget')
 z=1
 for a in v:
  z=sum((z*c)<<(int(k)*width) for k,c in collections.Counter(a).items() if k<=B)&mask
  if not z:return 0
 # No cross-digit carry: each coefficient <= total T, and sum <=T.
 return z%digit if T<digit else sum((z>>(j*width))&digit for j in range(B+1))
def raw_costs(c,d,w):
 rows,cap,nog=c;keys=list(cap);m=len(keys);ww={keys[k]:v for k,v in w.items() if k<m};extra=collections.Counter()
 for k,v in w.items():
  if k>=m:
   for i,a in nog[k-m]:
    for j in a:extra[i,j]+=v
 B=sum((cap[keys[k]] if k<m else len(nog[k-m])-1)*v for k,v in w.items())
 costs=[]
 for i,a in enumerate(d):
  z=[sum(ww.get(k,0)*v for k,v in rows[i][j].items())+extra[i,j] for j in bits(a)]
  lo=min(z);B-=lo;costs.append([v-lo for v in z])
 return costs,B
def reference(v,B):
 if B<0:return 0
 if sum(max(a) for a in v)<=B:return math.prod(len(a) for a in v)
 z={0:1}
 for a in v:
  q=collections.defaultdict(int)
  for i,c in z.items():
   for j in a:
    if i+j<=B:q[i+j]+=c
  z=q
 return sum(z.values())
def choose(c,d,maxcount=4):
 t=time.perf_counter();E=Engine(c);m=len(E.b);n=len(d);T=volume(d);raw=[a[bits(v)] for a,v in zip(E.A,d)]
 # Build candidate aggregate inequalities, score by min cost, then standardized slack.
 lo,hi=E.box(d);means=sum((a.mean(axis=0) for a in raw),np.zeros(m));vars=sum((a.var(axis=0) for a in raw),np.zeros(m))
 order=sorted(range(m),key=lambda j:(E.b[j]-means[j])/max(.001,vars[j]**.5))
 groups=[{j:1} for j in order[:12]]
 groups.extend({j:1 for j in order[:k]} for k in (3,8,16,32,64,m) if k<=m)
 # all capacities (exclude logical rows from this candidate, but other candidates may include them)
 groups.append({j:1 for j in range(len(c[1]))})
 seen=set();best=T;pr=None;ranked=[]
 for w in groups:
  sig=tuple(sorted(w))
  if sig in seen:continue
  seen.add(sig);ids=list(w);B=int(E.b[ids].sum());v=[]
  for a in raw:
   z=a[:,ids].sum(axis=1);x=int(z.min());v.append([int(y)-x for y in z]);B-=x
  if B<0:
   proof=dict(weights=list(w.items()),bound=0,method='aggregate_overload',budget=B)
   vv,bb=raw_costs(c,d,w);assert bb==B<0;return proof,round((time.perf_counter()-t)*1000,2)
  mu=sum(sum(a)/len(a) for a in v);var=sum(sum((x-sum(a)/len(a))**2 for x in a)/len(a) for a in v)
  ranked.append(((B-mu)/max(.001,var**.5),w,v,B))
 for _,w,v,B in sorted(ranked,key=lambda x:x[0])[:maxcount]:
  try:u=packed_count(v,B,T)
  except MemoryError:continue
  if u<best:best=u;pr=dict(weights=list(w.items()),bound=u,method='packed_exact_relaxation',budget=B)
 if pr:
  v,B=raw_costs(c,d,dict(pr['weights']));assert B==pr['budget'] and packed_count(v,B,T)==pr['bound']
 return pr,round((time.perf_counter()-t)*1000,2)
def run():
 small=0;nontrivial=0
 for seed in range(80):
  c=canonical(gen(4+seed%2,7100+seed,PROFILES[seed%12],True,seed%7));d=dom(c);p,_=choose(c,d)
  if p:
   v,B=raw_costs(c,d,dict(p['weights']));assert reference(v,B)==p['bound']>=exact(c,d);nontrivial+=1
  small+=1
 print('SMALL',small,nontrivial,flush=True)
 out=[]
 for k,profile in enumerate(PROFILES):
  c=canonical(gen(60,9200+k,profile));d=dom(c);p,ms=choose(c,d)
  row=dict(profile=profile,n=60,total=volume(d),upper=p['bound'] if p else volume(d),method=p['method'] if p else 'trivial',rows=len(p['weights']) if p else 0,ms=ms)
  out.append(row);print('DENSE',profile,'upper/total',row['upper']/row['total'],'rows',row['rows'],ms,flush=True)
  if p:(P/f'r120-{profile}-count-proof.json').write_text(json.dumps(p))
  (P/'r120-count-results.json').write_text(json.dumps(dict(small=small,nontrivial=nontrivial,rows=out),indent=2))
 for n,m in [(20,10),(60,20),(120,50),(250,100),(1000,200)]:
  for kind in ('tight','feasible_control'):
   c=canonical(random_dense(n,m,771+n))
   if kind=='feasible_control':
    # independent hidden feasible control, random choices; satisfy any all-0/1 nogood by using 2.
    rng=random.Random(n);p=[rng.choice([2,3]) for i in range(n)];use=collections.Counter()
    for i,j in enumerate(p):use.update(c[0][i][j])
    c=(c[0],{k:max(v,use[k]) for k,v in c[1].items()},c[2]);assert verify(c,p)
   d=dom(c);p,ms=choose(c,d,maxcount=2);row=dict(profile=kind,n=n,resources=m,total=volume(d),upper=p['bound'] if p else volume(d),method=p['method'] if p else 'trivial',rows=len(p['weights']) if p else 0,ms=ms)
   if kind=='feasible_control':assert row['upper']>=1
   out.append(row);print('RANDOM',kind,n,'upper/total',row['upper']/row['total'],'rows',row['rows'],ms,flush=True)
   (P/'r120-count-results.json').write_text(json.dumps(dict(small=small,nontrivial=nontrivial,rows=out),indent=2))
if __name__=='__main__':run()
