import random,collections,time,json,math
from pathlib import Path
from r126_ragged import make,queries
from r108_diverse import verify
from r120_bnb import dom,bits
from r113_weighted import check
from r109_global import fingerprint
P=Path(__file__).parent
class Sparse:
 def __init__(self,c):
  self.c=c;rows,cap,nog=c;self.b=list(cap.values())+[len(z)-1 for z in nog];ix={k:i for i,k in enumerate(cap)}
  self.a=[[{ix[k]:v for k,v in o.items()} for o in r] for r in rows];self.owner=[set() for _ in self.b]
  for k,cl in enumerate(nog,len(cap)):
   for i,js in cl:
    for j in js:self.a[i][j][k]=1
  self.support=[]
  for i,r in enumerate(self.a):
   u=set().union(*(o.keys() for o in r));self.support.append(u)
   for k in u:self.owner[k].add(i)
 def solve(self,d,seed,steps=1200):
  if any(v==0 for v in d):return 'empty',None,0
  rng=random.Random(seed);opts=[bits(v) for v in d];b=self.b;rows=self.a;N=len(rows);low=[0]*len(b)
  # Exact mandatory use, including rows absent from individual alternatives.
  for i,js in enumerate(opts):
   a=rows[i][js[0]]
   for k,v in a.items():
    low[k]+=min(rows[i][j].get(k,0) for j in js)
  for k,v in enumerate(low):
   if v>b[k]:
    w={k:1};assert check(self.c,[set(a) for a in opts],w)[0];return 'certificate',w,0
  p=[rng.choice(a) for a in opts];load=[0]*len(b)
  for i,j in enumerate(p):
   for k,v in rows[i][j].items():load[k]+=v
  best=math.inf;tab={};pen=[1.]*len(b)
  def term(k,v):return pen[k]*max(0,v-b[k])**2/max(1,min(b[k],32))**2
  for t in range(steps):
   bad=[k for k,v in enumerate(load) if v>b[k]]
   if not bad:return 'witness',p,t
   if t%15==0:
    for k in bad:pen[k]=min(30,pen[k]+1)
   k=rng.choice(bad);eligible=[i for i in self.owner[k] if len(opts[i])>1 and rows[i][p[i]].get(k,0)>0]
   if not eligible:continue
   sample=rng.sample(eligible,min(36,len(eligible)));bestmove=None;bestval=math.inf
   for i in sample:
    old=rows[i][p[i]]
    for j in opts[i]:
     if j==p[i] or tab.get((i,j),-1)>t:continue
     new=rows[i][j];keys=old.keys()|new.keys();delta=sum(term(h,load[h]+new.get(h,0)-old.get(h,0))-term(h,load[h]) for h in keys)
     # require improvement in violated row or allow other improving moves
     if new.get(k,0)>=old.get(k,0) and delta>=0:continue
     if delta<bestval:bestval=delta;bestmove=i,j
   if bestmove is None:continue
   i,j=bestmove;old=p[i]
   for k,v in rows[i][old].items():load[k]-=v
   for k,v in rows[i][j].items():load[k]+=v
   p[i]=j;tab[i,old]=t+rng.randint(4,12)
  return ('witness',p,steps) if all(x<=y for x,y in zip(load,b)) else ('unknown',None,steps)
def run():
 n=10000;m=100;c,p=make(n,m,11721,'sparse');rows,cap,nog=c
 # widen operation 0 to 1024 real distinct sparse alternatives, leaving reference choice valid.
 rng=random.Random(661);seen={tuple(sorted(o.items())) for o in rows[0]}
 while len(rows[0])<1024:
  a={('r',k):rng.randint(1,25) for k in rng.sample(range(m),5)};s=tuple(sorted(a.items()))
  if s not in seen:rows[0].append(a);seen.add(s)
 assert verify(c,p)
 t=time.perf_counter();E=Sparse(c);prep=(time.perf_counter()-t)*1000
 # resource-incidence graph density (not coefficient density): exact shared-resource pairs.
 v=[sum(1<<i for i in a) for a in E.owner[:m]];edges=0
 for i,s in enumerate(E.support):
  q=0
  for k in s:
   if k<m:q|=v[k]
  edges+=q.bit_count()-1
 density=edges/(n*(n-1));sizes=list(map(len,rows));out=[];t=time.perf_counter()
 for j,d in enumerate(queries(c,17811,6)):
  z,e,k=E.solve(d,771+j,1200)
  if z=='witness':assert verify(c,e) and all(v>>x&1 for v,x in zip(d,e))
  if z=='certificate':assert check(c,[set(bits(v)) for v in d],e)[0]
  out.append(dict(query=j,status=z,steps=k,domain=d,evidence=e));print('SPARSE',j,z,k,flush=True)
 # independent empty-domain rejection, not silently fabricated alternative.
 d=list(dom(c));d[0]=0;assert E.solve(d,0)[0]=='empty'
 row=dict(n=n,resources=m,logical=len(nog),options=sum(sizes),min_options=min(sizes),max_options=max(sizes),nonzeros=sum(len(o) for r in rows for o in r),primal_density=density,prep_ms=round(prep,2),ms=round((time.perf_counter()-t)*1000,2),results=dict(collections.Counter(x['status'] for x in out)),model=fingerprint(c),evidence=out)
 (P/'r126-sparse-results.json').write_text(json.dumps(row,separators=(',',':')));print({k:v for k,v in row.items() if k!='evidence'},flush=True)
if __name__=='__main__':run()
