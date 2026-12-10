import collections,itertools,random,time,json,math,hashlib
from pathlib import Path
from r120_propagation import canonical,Prop,audit
from r120_bnb import dom,bits
from r108_diverse import gen,PROFILES,verify
from r109_global import fingerprint
from r113_weighted import cp,check,cert
P=Path(__file__).parent
def coefficients(c,w):
 rows,cap,nog=c;keys=list(cap);m=len(keys);ww={keys[k]:v for k,v in w.items() if k<m};extra=collections.Counter()
 for k,v in w.items():
  if k>=m:
   for i,a in nog[k-m]:
    for j in a:extra[i,j]+=v
 B=sum((cap[keys[k]] if k<m else len(nog[k-m])-1)*v for k,v in w.items())
 return [[sum(ww.get(k,0)*v for k,v in z.items())+extra[i,j] for j,z in enumerate(r)] for i,r in enumerate(rows)],B
def generalize(c,d,w):
 costs,B=coefficients(c,w);full=dom(c)
 base=sum(min(a) for a in costs);inc=[min(a[j] for j in bits(v))-min(a) for a,v in zip(costs,d)]
 ids=[];s=base
 for i in sorted(range(len(d)),key=lambda i:-inc[i]):
  if s>B:break
  if inc[i]<=0:break
  ids.append(i);s+=inc[i]
 if s<=B:return None
 # widen each predicate to all alternatives above its current threshold; then lower threshold if still contradictory.
 g={}
 for i in ids:
  a=costs[i];old=min(a[j] for j in bits(d[i]));lower=min(a)
  for x in sorted(set(a)):
   if x>old:break
   if s-old+x>B:s+=x-old;old=x;break
  if old>lower:g[i]=sum(1<<j for j,v in enumerate(a) if v>=old)
 dd=tuple(g.get(i,v) for i,v in enumerate(full))
 assert all(x&y==x for x,y in zip(d,dd)) and check(c,[set(bits(v)) for v in dd],w)[0]
 return g
def entails(a,b):return a.keys()<=b.keys() and all(b[i]&v==b[i] for i,v in a.items())
class Library:
 def __init__(self,c):
  self.c=c;self.fp=fingerprint(c);self.full=dom(c);self.rules=[];self.active=[];self.index=collections.defaultdict(set)
 def add(self,g,w):
  d=tuple(g.get(i,a) for i,a in enumerate(self.full));assert check(self.c,[set(bits(v)) for v in d],w)[0]
  if any(entails(self.rules[k][0],g) for k in self.active):return False
  k=len(self.rules);self.rules.append((g,w));self.active=[j for j in self.active if not entails(g,self.rules[j][0])];self.active.append(k)
  if g:self.index[min(g)].add(k)
  else:self.index[-1].add(k)
  return True
 def hit(self,d):
  cand=set(self.index[-1])
  for i,a in enumerate(d):
   if a!=self.full[i]:cand.update(self.index[i])
  for k in self.active:
   if k in cand and all(d[i]&a==d[i] for i,a in self.rules[k][0].items()):return k
 def propagate(self,d):
  d=list(d);log=[]
  while True:
   change=False
   for k in self.active:
    g,w=self.rules[k]
    if any(not d[i]&a for i,a in g.items()):continue
    rem=[i for i,a in g.items() if d[i]&a!=d[i]]
    if not rem:return tuple(d),log,k
    if len(rem)==1:
     i=rem[0];v=d[i]&~g[i]
     if v!=d[i]:log.append((k,i,d[i],v));d[i]=v;change=True
   if not change:return tuple(d),log,None
 def replay(self,d,log,conflict):
  d=list(d)
  for k,i,old,new in log:
   g,w=self.rules[k]
   if d[i]!=old or i not in g or new!=old&~g[i] or any(d[j]&a!=d[j] for j,a in g.items() if j!=i) or not new:return False
   d[i]=new
  if conflict is not None:
   g,w=self.rules[conflict]
   if not all(d[i]&a==d[i] for i,a in g.items()):return False
  return True
def learn(L,E,d):
 lo,hi=E.box(d);bad=[int(k) for k in (lo>E.b).nonzero()[0]]
 if bad:w={max(bad,key=lambda k:int(lo[k]-E.b[k])):1}
 else:
  z=cert(L.c,[set(bits(a)) for a in d],.25)
  if not z:return False
  w=z[0]
 g=generalize(L.c,d,w)
 return L.add(g,w) if g is not None else False
def query(c,d):
 from r120_bnb import Engine
 E=Engine(c);a=E.witness(d,.5)
 return a is not None
def fixture(c,rng,nq):
 # varied assumed option sets; generate group predicates independently of learned rules
 full=dom(c)
 for z in range(nq):
  d=list(full)
  for i in rng.sample(range(len(full)),rng.randint(3,min(12,len(full)))):
   d[i]=sum(1<<j for j in rng.sample(bits(full[i]),rng.randint(1,max(1,len(bits(full[i]))//2))))
  yield tuple(d)
def run():
 small=0;out=[]
 for seed in range(72):
  c=canonical(gen(4+seed%2,7110+seed,PROFILES[seed%12],True,seed%7));E=Prop(c);L=Library(c);rng=random.Random(seed)
  for d in fixture(c,rng,8):learn(L,E,d)
  for d in fixture(c,rng,8):
   e,log,k=L.propagate(d);assert L.replay(d,log,k)
   truth=[p for p in itertools.product(*(bits(v) for v in d)) if verify(c,p)]
   if k is not None:assert not truth
   else:assert all(all(v>>j&1 for j,v in zip(p,e)) for p in truth)
   if L.hit(d) is not None:assert not truth
  small+=1
 print('SMALL',small,flush=True)
 for k,profile in enumerate(PROFILES):
  c=canonical(gen(60,9200+k,profile));E=Prop(c);L=Library(c);rng=random.Random(791+k);train=list(fixture(c,rng,30));t=time.perf_counter()
  for d in train:learn(L,E,d)
  trainms=(time.perf_counter()-t)*1000
  # Held-out random queries, plus reuse queries built from original training assumptions, NOT from learned rules.
  tests=list(fixture(c,rng,30))
  full=dom(c)
  for d in train:
   a=list(d);ids=[i for i,v in enumerate(a) if v==full[i]]
   for i in rng.sample(ids,4):a[i]=1<<rng.choice(bits(full[i]))
   tests.append(tuple(a))
  hit=prop=checked=0;changes=0;miss=0;tim=0;baseline=0
  for j,d in enumerate(tests):
   t=time.perf_counter();h=L.hit(d);dd,log,z=L.propagate(d);assert L.replay(d,log,z);tim+=(time.perf_counter()-t)*1000
   if h is not None:hit+=1;assert z is not None
   elif z is not None:prop+=1
   changes+=len(log)
   if z is not None:
    t=time.perf_counter();st=cp(c,[set(bits(v)) for v in d],.6);baseline+=(time.perf_counter()-t)*1000
    assert st!='possible';checked+=st=='impossible';miss+=st=='unknown'
  row=dict(profile=profile,train=30,tests=60,rules=len(L.active),learned_total=len(L.rules),hit=hit,propagation_conflicts=prop,pruned_steps=changes,cp_checked=checked,cp_unknown=miss,train_ms=round(trainms,2),lookup_ms=round(tim,2),cp_hit_ms=round(baseline,2),ranks=sorted(set(len(L.rules[j][0]) for j in L.active)))
  out.append(row);print(json.dumps(row),flush=True);(P/'r121-learn-results.json').write_text(json.dumps(dict(small=small,rows=out),indent=2))
  (P/f'r121-{profile}-library.json').write_text(json.dumps(dict(model=L.fp,rules=[dict(group=list(L.rules[j][0].items()),weights=list(L.rules[j][1].items())) for j in L.active]),separators=(',',':')))
if __name__=='__main__':run()
