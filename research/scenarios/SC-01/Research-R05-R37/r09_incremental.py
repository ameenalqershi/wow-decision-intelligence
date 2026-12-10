import json,time,heapq,resource
from pathlib import Path
import numpy as np
from r08_graph import csr,graph,make
P=Path(__file__).parent
class Incremental:
 def __init__(self,n,u,v,p,release):
  order,cycles,_,self.off,self.ch=graph(n,u,v);assert not cycles and len(order)==n
  self.order=order;self.roff,self.parent=csr(n,v,u);self.rank=np.empty(n,dtype=np.int64);self.rank[order]=np.arange(n)
  self.p=p.tolist();self.rel=release.tolist();self.end=self.full()
 def value(self,i,end):
  t=self.rel[i]
  for j in self.parent[self.roff[i]:self.roff[i+1]]:t=max(t,end[j])
  return t+self.p[i]
 def full(self):
  end=[0]*len(self.p)
  for i in self.order:end[i]=self.value(i,end)
  return end
 def update(self,changes):
  heap=[];queued=set();processed=changed=0
  def put(i):
   if i not in queued:queued.add(i);heapq.heappush(heap,(int(self.rank[i]),i))
  for i,p,r in changes:
   self.p[i]=p;self.rel[i]=r;put(i)
  while heap:
   _,i=heapq.heappop(heap);queued.remove(i);processed+=1
   e=self.value(i,self.end)
   if e==self.end[i]:continue
   self.end[i]=e;changed+=1
   for j in self.ch[self.off[i]:self.off[i+1]]:put(j)
  return processed,changed
def audit(n,partition,seed):
 rng,u,v,p,release,hard=make(n,seed)
 if partition:
  ok=u//1000==v//1000;u=u[ok];v=v[ok]
 st=time.perf_counter();model=Incremental(n,u,v,p,release);setup=(time.perf_counter()-st)*1000
 rows=[]
 groups=[[(n//2,20,0)],[(n//2,1,0)],[(n//2+2,3,10000000)],[(n//2+2,3,0)]]
 if partition:
  targets=rng.choice(n,20,replace=False)
  groups.append([(int(i),int(rng.integers(1,10)),int(rng.integers(0,500))) for i in targets])
 else:groups.append([(0,5,10000000)])
 for j,changes in enumerate(groups):
  st=time.perf_counter();processed,changed=model.update(changes);ms=(time.perf_counter()-st)*1000
  st=time.perf_counter();full=model.full();fm=(time.perf_counter()-st)*1000
  assert full==model.end
  rows.append(dict(batch=j+1,edits=len(changes),visited=processed,changed=changed,incremental_ms=round(ms,3),full_ms=round(fm,3),exact_match=True))
 row=dict(n=n,edges=len(u),partitioned=partition,setup_ms=round(setup,2),batches=rows,peak_rss_kib=resource.getrusage(resource.RUSAGE_SELF).ru_maxrss)
 print(json.dumps(row),flush=True);return row
if __name__=='__main__':
 rows=[]
 for n,partition in [(100000,True),(1000000,True),(1000000,False)]:
  rows.append(audit(n,partition,332));(P/'r09-incremental-results.json').write_text(json.dumps(rows,indent=2))
