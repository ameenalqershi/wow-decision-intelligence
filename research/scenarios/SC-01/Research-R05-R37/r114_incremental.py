import collections,random,time,json
from pathlib import Path
from r113_weighted import make,cert
from r108_diverse import gen,PROFILES
from r108_jointcert import indexed
from r112_general_core import candidate
P=Path(__file__).parent
def full(c,d,w):
 rows,cap,nog=c;assert not nog
 return sum(min(sum(w.get(k,0)*v for k,v in rows[i][j].items()) for j in a) for i,a in enumerate(d))-sum(cap[k]*v for k,v in w.items())
class Cache:
 def __init__(self,c,queries):
  self.rows,self.cap,self.nog=c;assert not self.nog;self.q=queries
  self.inv=collections.defaultdict(set)
  self.low=[];self.margin=[]
  for a,(d,w) in enumerate(queries):
   for k in w:self.inv[k].add(a)
   low=[self.minimum(i,d[i],w) for i in range(len(d))]
   self.low.append(low);self.margin.append(sum(low)-sum(self.cap[k]*v for k,v in w.items()))
 def minimum(self,i,d,w):
  return min(sum(w.get(k,0)*v for k,v in self.rows[i][j].items()) for j in d)
 def capacity(self,k,v):
  assert v>=0;delta=v-self.cap[k];self.cap[k]=v
  for a in self.inv[k]:self.margin[a]-=delta*self.q[a][1][k]
 def coefficient(self,i,j,k,v):
  assert v>=0 and k in self.cap
  self.rows[i][j][k]=v
  for a in self.inv[k]:
   d,w=self.q[a]
   if j not in d[i]:continue
   x=self.minimum(i,d[i],w);self.margin[a]+=x-self.low[a][i];self.low[a][i]=x
 def domain(self,a,i,d):
  assert d and set(d)<=set(range(len(self.rows[i])))
  dom,w=self.q[a];dom[i]=set(d);x=self.minimum(i,d,w);self.margin[a]+=x-self.low[a][i];self.low[a][i]=x
def campaign(c,queries,seed,edits):
 r=random.Random(seed);t=time.perf_counter();x=Cache(c,queries);prep=(time.perf_counter()-t)*1000
 assert x.margin==[full(c,*q) for q in queries]
 inc=fullms=0;flips=0;checks=0;keys=list(c[1]);n=len(c[0])
 for z in range(edits):
  before=[v>0 for v in x.margin];typ=z%3;t=time.perf_counter()
  if typ==0:
   k=r.choice(keys);x.capacity(k,max(0,c[1][k]+r.choice([-7,-1,1,7])))
  elif typ==1:
   i=r.randrange(n);j=r.randrange(len(c[0][i]));k=r.choice(keys);x.coefficient(i,j,k,max(0,c[0][i][j].get(k,0)+r.choice([-3,-1,1,3])))
  else:
   a=r.randrange(len(queries));i=r.randrange(n);x.domain(a,i,r.sample(range(len(c[0][i])),r.randint(1,len(c[0][i]))))
  inc+=(time.perf_counter()-t)*1000;flips+=sum(a!=(b>0) for a,b in zip(before,x.margin))
  # For larger data, independent full evaluation every fifth update, and at final.
  if n<=100 or z%5==0 or z==edits-1:
   t=time.perf_counter();ref=[full(c,*q) for q in queries];fullms+=(time.perf_counter()-t)*1000
   assert ref==x.margin;checks+=len(ref)
 return dict(n=n,queries=len(queries),edits=edits,full_margin_checks=checks,certificate_status_changes=flips,setup_ms=round(prep,2),incremental_ms=round(inc,3),full_check_ms=round(fullms,2),full_evaluations=checks//len(queries),all_exact=True)
def run():
 out=[]
 for n,m in [(100,5),(1000,8),(5000,12),(10000,12)]:
  c,d=make(n,m,321+n,'tight');z=cert(c,d,6);assert z
  keys=list(c[1]);w={keys[k]:v for k,v in z[0].items()};rng=random.Random(n);queries=[([set(a) for a in d],w)]
  for q in range(15):
   v={k:rng.randint(1,9) for k in rng.sample(keys,rng.randint(2,m))}
   queries.append(([set(a) if rng.random()<.95 else set(range(len(r))) for a,r in zip(d,c[0])],v))
  r=campaign(c,queries,n,30);r['profile']='random_unique_dense';out.append(r);print(json.dumps(r),flush=True);(P/'r114-incremental-results.json').write_text(json.dumps(out,indent=2))
 for k,p in enumerate(PROFILES):
  cc=gen(60,9200+k,p);d,_,bad=indexed(cc);assert not bad
  a=candidate(cc,d,771+k);assert a
  # Use resource-only relaxation of original model; ignoring nogoods is safe for impossibility.
  c=(cc[0],cc[1],[]);_,pred,K,*_=a;dd=[set(v) for v in d]
  for i,v in pred:dd[i]&=v
  queries=[(dd,{v:1 for v in K})]
  # Domain reductions from original model are conditional inputs; after edits, they are NOT assumed
  # globally valid. This campaign treats them as explicit predicates, not cached propagation.
  r=campaign(c,queries,772+k,12);r['profile']=p;out.append(r);print(json.dumps(r),flush=True);(P/'r114-incremental-results.json').write_text(json.dumps(out,indent=2))
if __name__=='__main__':run()
