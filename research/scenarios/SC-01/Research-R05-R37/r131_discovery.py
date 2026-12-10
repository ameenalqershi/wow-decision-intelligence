import random,collections,itertools,time,json,math,hashlib
from pathlib import Path
import numpy as np
from r126_ragged import make
from r120_bnb import dom,bits
from r108_diverse import verify
from r113_weighted import check
from r109_global import fingerprint
P=Path(__file__).parent
def worlds(c):
 return [p for p in itertools.product(*(range(len(r)) for r in c[0])) if verify(c,p)]
def dual(c,F):
 # A removed-option set must hit every feasible assignment; minimal transversals
 # are exactly maximal forbidden rectangles with nonempty coordinate domains.
 sizes=list(map(len,c[0]));off=np.cumsum([0]+sizes).tolist()
 allm=[((1<<k)-1)<<off[i] for i,k in enumerate(sizes)]
 H={0};peak=1
 for p in F:
  edge=sum(1<<(off[i]+j) for i,j in enumerate(p));new=set()
  for h in H:
   if h&edge:new.add(h);continue
   for j in bits(edge):
    z=h|1<<j
    if not any(z&a==a for a in allm):new.add(z)
  H=set()
  for z in sorted(new,key=int.bit_count):
   if not any(h&z==h for h in H):H.add(z)
  peak=max(peak,len(H))
 return {tuple(((1<<k)-1)^((h>>off[i])&((1<<k)-1)) for i,k in enumerate(sizes)) for h in H},peak
def ref(c,F):
 full=dom(c);masks=[]
 for i,v in enumerate(full):
  masks.append([sum(1<<q for q,p in enumerate(F) if a>>p[i]&1) for a in range(v+1)])
 U=(1<<len(F))-1;out=set();bad=total=0
 def support(d):
  z=U
  for i,a in enumerate(d):z&=masks[i][a]
  return z
 for d in itertools.product(*(range(1,v+1) for v in full)):
  total+=1
  if support(d):continue
  bad+=1
  if all(support(d[:i]+(a|1<<j,)+d[i+1:]) for i,a in enumerate(d) for j in bits(full[i]^a)):out.add(d)
 return out,total,bad
def small():
 stats=collections.Counter();maxrank=0;out=[]
 for s in range(36):
  c,_=make(4+s%2,5,31100+s,'dense' if s%2 else 'sparse',True)
  F=worlds(c);a,peak=dual(c,F);b,total,bad=ref(c,F);assert a==b
  full=dom(c);ranks=[sum(v!=w for v,w in zip(d,full)) for d in a];maxrank=max([maxrank]+ranks)
  stats.update(models=1,worlds=len(F),rectangles=total,forbidden=bad,maximal_forbidden=len(a))
  out.append(dict(seed=31100+s,model=fingerprint(c),domains=list(full),worlds=len(F),rectangles=total,forbidden=bad,relations=[list(d) for d in sorted(a)],peak=peak))
 print('SMALL',dict(stats),'maxrank',maxrank,flush=True)
 (P/'r131-exact-discovery.json').write_text(json.dumps(dict(stats=dict(stats),maxrank=maxrank,models=out),separators=(',',':')))
class Model:
 def __init__(self,c):
  self.c=c;rows,cap,nog=c;keys=list(cap);self.B=np.array(list(cap.values()),dtype=np.int64);self.n=len(rows);self.m=len(keys);self.full=dom(c);self.sizes=list(map(len,rows));self.off=np.cumsum([0]+self.sizes)
  ix={k:j for j,k in enumerate(keys)};self.A=np.zeros((self.off[-1],self.m),dtype=np.int16)
  for i,r in enumerate(rows):
   for j,z in enumerate(r):
    for k,v in z.items():self.A[self.off[i]+j,ix[k]]=v
  self.base=np.minimum.reduceat(self.A,self.off[:-1],axis=0).astype(np.int64)
 def discover(self,w,rng):
  score=self.A@w;B=int(self.B@w);base=np.minimum.reduceat(score,self.off[:-1]);mx=np.maximum.reduceat(score,self.off[:-1]);s=int(base.sum())
  if s>B:return None
  if int(mx.sum())<=B:return None
  inc=mx-base;ids=np.flatnonzero(inc>0);rng.shuffle(ids);chosen={};threshold={}
  # Automatically choose a threshold predicate on each encountered operation.
  for i in ids:
   i=int(i);a=score[self.off[i]:self.off[i+1]];v=sorted(set(map(int,a)));t=v[rng.randrange(1,len(v))];threshold[i]=t;s+=t-int(base[i])
   if s>B:break
  if s<=B:
   for i in ids:
    i=int(i);old=threshold[i];threshold[i]=int(mx[i]);s+=int(mx[i])-old
    if s>B:break
  if s<=B:return None
  # Widen every predicate as far as certificate permits. Later widening only decreases margin,
  # so a rejected enlargement cannot become valid later for this fixed weight vector.
  order=list(threshold);rng.shuffle(order)
  for i in order:
   a=score[self.off[i]:self.off[i+1]];old=threshold[i]
   t=next(v for v in sorted(set(map(int,a))) if s-old+v>B)
   s+=t-old
   if t>base[i]:chosen[i]=sum(1<<j for j,v in enumerate(a) if v>=t)
  assert s>B
  # Exact one-option widening minimality for this certificate, not full model minimality.
  for i,mask in chosen.items():
   a=score[self.off[i]:self.off[i+1]];t=min(int(a[j]) for j in bits(mask))
   assert all(s-t+int(a[j])<=B for j in bits(self.full[i]^mask))
  d=tuple(chosen.get(i,v) for i,v in enumerate(self.full))
  lo=np.array([self.A[self.off[i]+np.array(bits(v))].min(axis=0) for i,v in enumerate(d)],dtype=np.int64).sum(axis=0)
  return chosen,s-B,bool(np.all(lo<=self.B))
def large():
 out=[]
 for n,m,profile in [(60,20,'dense'),(250,100,'dense'),(1000,200,'dense'),(10000,100,'sparse')]:
  c,_=make(n,m,47211+n,profile);E=Model(c);rng=random.Random(901+n);t=time.perf_counter();rs={};joint=0
  # No queried group or planted target provided: derive relations directly from coefficients.
  for k in range(32 if n<10000 else 12):
   w=np.zeros(m,dtype=np.int64)
   for j in rng.sample(range(m),[1,3,8,16][k%4]):w[j]=rng.randint(1,5)
   z=E.discover(w,rng)
   if z is None:continue
   g,gap,multi=z;key=tuple(sorted(g.items()))
   if key in rs:continue
   ww={j:int(v) for j,v in enumerate(w) if v};d=[set(bits(g.get(i,v))) for i,v in enumerate(E.full)]
   ok,margin=check(c,d,ww);assert ok and margin==gap
   rs[key]=dict(group=list(key),weights=list(ww.items()),margin=gap,not_single_resource=multi);joint+=multi
  rank=[len(g) for g in rs];row=dict(n=n,m=m,profile=profile,options=sum(E.sizes),nonzeros=int(np.count_nonzero(E.A)),rules=len(rs),joint_only=joint,rank_range=[min(rank),max(rank)] if rank else [],ms=round((time.perf_counter()-t)*1000,2),model=fingerprint(c))
  out.append(row);print('LARGE',row,flush=True);(P/'r131-autonomous-results.json').write_text(json.dumps(out,indent=2));(P/f'r131-{n}-rules.json').write_text(json.dumps(list(rs.values()),separators=(',',':')))
if __name__=='__main__':small();large()
