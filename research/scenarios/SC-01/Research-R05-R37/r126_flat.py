import numpy as np,math,collections,time,json,random
from pathlib import Path
from r126_ragged import make,queries,Ragged
from r122_bank import make as oldmake
from r120_bnb import bits
from r108_diverse import verify
from r109_global import fingerprint
P=Path(__file__).parent
class Flat:
 def __init__(self,c):
  self.c=c;E=Ragged(c);self.B=E.b;self.A=np.concatenate(E.A,axis=0);sizes=list(map(len,E.A));self.offset=np.cumsum([0]+sizes);self.owner=np.repeat(np.arange(len(sizes)),sizes);self.n=len(sizes);self.width=np.max(np.array([a.max(axis=0)-a.min(axis=0) for a in E.A]),axis=0)
 def solve(self,d,seed,seconds=2):
  rng=np.random.default_rng(seed);A=self.A;B=self.B;n=self.n;offset=self.offset;owner=self.owner;opts=[np.array(bits(v))+offset[i] for i,v in enumerate(d)];free=[i for i,a in enumerate(opts) if len(a)>1];choices=np.concatenate([opts[i] for i in free]);own=owner[choices];p=np.array([rng.choice(a) for a in opts]);load=A[p].sum(axis=0);scale=np.maximum(1.,self.width);scale[len(self.c[1]):]=1
  best=math.inf;bp=p.copy();last=0;steps=0;tab=np.zeros(len(A),dtype=np.int64);w=np.ones(len(B));start=time.perf_counter()
  while time.perf_counter()-start<seconds:
   if np.all(load<=B):return (p-offset[:-1]).tolist(),steps
   near=np.flatnonzero(load+self.width>B);z=np.maximum(load[near]-B[near],0)/scale[near];score=float(z@z)
   if score<best-1e-12:best=score;bp=p.copy();last=steps
   if steps-last>max(60,len(free)//2):
    p=bp.copy()
    for i in rng.choice(free,max(1,len(free)//30),replace=False):p[i]=rng.choice(opts[i])
    load=A[p].sum(axis=0);tab[:]=0;w[:]=1;last=steps
   if steps%max(5,len(free)//20)==0:w=np.maximum(1,np.minimum(w+.8*(load>B),35)*.99)
   near=np.flatnonzero(load+self.width>B)
   # No rectangular padding: score only actual admissible options.
   z=np.maximum(load[near]-B[near]+A[np.ix_(choices,near)]-A[np.ix_(p[own],near)],0)/scale[near]
   raw=(z*z).sum(axis=1);cost=(z*z*w[near]).sum(axis=1);cost[(choices==p[own])|((tab[choices]>steps)&(raw>=best-1e-12))]=np.inf
   if not np.isfinite(cost).any():tab[:]=0;steps+=1;continue
   j=int(np.argmin(cost+rng.random(len(cost))*1e-10));i=own[j];old=p[i];p[i]=choices[j];load+=A[p[i]]-A[old];tab[old]=steps+int(rng.integers(4,12));steps+=1
  if np.all(load<=B):return (p-offset[:-1]).tolist(),steps
  return None,steps
def run():
 out=[]
 for r in json.load(open(P/'r126-ragged-results.json'))['rows']:
  n,m,profile=r['n'],r['resources'],r['profile'];c,_=make(n,m,1721+n,profile);F=Flat(c);ev=[]
  for e in json.load(open(P/f'r126-ragged-{n}-{profile}-evidence.json')):
   if e['status']!='unknown':continue
   d=tuple(e['domain']);t=time.perf_counter();p,k=F.solve(d,9161+e['query'],1.5 if n<1000 else 2.5)
   if p is not None:assert verify(c,p) and all(v>>j&1 for v,j in zip(d,p))
   q=dict(query=e['query'],domain=d,witness=p,steps=k,ms=round((time.perf_counter()-t)*1000,2));ev.append(q);print('RAGGED',n,profile,q['query'],p is not None,k,flush=True)
  out.append(dict(n=n,profile=profile,model=fingerprint(c),results=dict(collections.Counter('possible' if e['witness'] is not None else 'unknown' for e in ev)),evidence=ev));(P/'r126-flat-results.json').write_text(json.dumps(out,indent=2))
 # Old campaign remains fixed at four alternatives for fair paired comparison.
 prev=[]
 for r in json.load(open(P/'r125-lns-results.json')):
  n,m=r['n'],r['resources'];c=oldmake(n,m,791+n,0.0);F=Flat(c);ev=[]
  for e in r['queries']:
   if e['path']!='unknown':continue
   d=tuple(e['domain']);t=time.perf_counter();p,k=F.solve(d,9161+e['query'],1.2 if n<1000 else 3)
   if p is not None:assert verify(c,p) and all(v>>j&1 for v,j in zip(d,p))
   ev.append(dict(query=e['query'],domain=d,witness=p,steps=k,ms=round((time.perf_counter()-t)*1000,2)));print('OLD',n,e['query'],p is not None,k,flush=True)
  prev.append(dict(n=n,resources=m,model=fingerprint(c),results=dict(collections.Counter('possible' if e['witness'] is not None else 'unknown' for e in ev)),evidence=ev));(P/'r126-flat-old-results.json').write_text(json.dumps(prev,indent=2))
if __name__=='__main__':run()
