import json,time,resource
from pathlib import Path
import numpy as np
from multi_erp_stress import gen,verify
from discovery_bottlenecks import plan,rank
P=Path(__file__).parent
class Replay:
 def __init__(self,c,s):
  self.c=c;self.s=s;self.n=c['n'];n=self.n
  op=np.tile(np.arange(n),2);mat=np.r_[c['mat1'],c['mat2']];q=np.r_[c['q1'],c['q2']]
  ix=np.lexsort((op,s[op],mat));a=mat[ix];cum=q[ix].cumsum(dtype=np.int64);first=np.r_[0,np.flatnonzero(a[1:]!=a[:-1])+1]
  need=cum-np.repeat(np.r_[0,cum[first[1:]-1]],np.diff(np.r_[first,len(ix)]))
  b=np.argmax(c['supply'][a]>=need[:,None],axis=1);assert np.all(c['supply'][a,b]>=need)
  ready=np.empty(2*n,dtype=np.int64);ready[ix]=c['receipt_ticks'][b];assert np.all(ready[:n]<=s) and np.all(ready[n:]<=s)
  order=np.lexsort((s,c['machine']));pm=np.full(n,-1,dtype=np.int64);same=c['machine'][order[1:]]==c['machine'][order[:-1]];pm[order[1:][same]]=order[:-1][same]
  self.pm=pm.tolist();self.pred=c['pred'].tolist();self.p=c['p'].tolist();self.w=c['w'].tolist();self.d=c['due'].tolist();self.rel=c['release'].tolist();self.m=c['machine'].tolist();self.a=c['mat1'].tolist();self.b=c['mat2'].tolist();self.r1=ready[:n].tolist();self.r2=ready[n:].tolist();self.off=c['offsets'].tolist();self.shift=c['shift'].tolist()
  plants=c['plants'];self.plants=plants;po=np.argsort(s,kind='stable');g=po//4%plants;ix=np.argsort(g,kind='stable');self.orders=np.split(po[ix],np.cumsum(np.bincount(g,minlength=plants))[:-1])
  self.ends=[0]*n;self.base=np.empty(n,dtype=np.int64);self.basecost=[]
  for plant in range(plants):
   z,x=self.replay(plant);self.base[self.orders[plant]]=x;self.basecost.append(z)
  assert np.all(self.base<=s);assert verify(c,self.base)[0]==sum(self.basecost)
  end=self.base+c['p'];p=c['p'];pe=np.where(c['pred']>=0,end[np.maximum(0,c['pred'])],0);me=np.where(pm>=0,end[np.maximum(0,pm)],0);base=np.maximum.reduce([pe,me,c['release']])
  t=np.maximum.reduce([base,ready[:n],ready[n:]])
  off=c['offsets'][c['machine']];shift=c['shift'][c['machine']]
  def cal(t):
   t=np.maximum(t,off);phase=(t-off)%24;return t+np.where(phase+p>shift,24-phase,0)
  assert np.array_equal(cal(t),self.base)
  # If removing this resource changes no local start at the baseline, then by induction it cannot change any replay start.
  cm=np.bincount(c['machine'],weights=self.base-t,minlength=c['m'])
  cq=np.bincount(c['mat1'],weights=self.base-cal(np.maximum(base,ready[n:])),minlength=c['k'])+np.bincount(c['mat2'],weights=self.base-cal(np.maximum(base,ready[:n])),minlength=c['k'])
  self.candidates={'calendar':cm,'material':cq}
 def replay(self,plant,kind=None,target=-1):
  end=self.ends;p=self.p;pred=self.pred;pm=self.pm;m=self.m;rel=self.rel;r1=self.r1;r2=self.r2;a=self.a;b=self.b;off=self.off;shift=self.shift;w=self.w;d=self.d
  z=0;out=[]
  for i0 in self.orders[plant]:
   i=int(i0);j=m[i];t=max(rel[i],end[pred[i]] if pred[i]>=0 else 0,end[pm[i]] if pm[i]>=0 else 0,0 if kind=='material' and a[i]==target else r1[i],0 if kind=='material' and b[i]==target else r2[i])
   t=max(t,off[j]);phase=(t-off[j])%24
   window=24 if kind=='calendar' and j==target else shift[j]
   if phase+p[i]>window:t+=24-phase
   end[i]=t+p[i];out.append(t);z+=w[i]*max(0,end[i]-d[i])
  return z,np.asarray(out,dtype=np.int64)
 def test(self,kind,i):
  c=self.c;N=c['m'] if kind=='calendar' else c['k'];plant=i//(N//self.plants)
  z,x=self.replay(plant,kind,i);assert np.all(x<=self.base[self.orders[plant]])
  return self.basecost[plant]-z,x,plant
def run(n,m,k,plants,profile,seed,full):
 c=gen(n,m,k,plants,profile,seed)
 if n==1000000:s=np.load(P/'multi-1000000-EDD-starts.npz')['starts'];z=verify(c,s)[0]
 else:s,z=plan(c)
 st=time.perf_counter();r=Replay(c,s);local=rank(c,s);setup_ms=(time.perf_counter()-st)*1000;stats={}
 for kind,scores,prior in [('calendar',r.candidates['calendar'],local[0]),('material',r.candidates['material'],local[1])]:
  st=time.perf_counter();positive=np.flatnonzero(scores>0)
  if full:targets=np.arange(len(scores))
  else:
   old=np.argsort(-prior,kind='stable')[:10];new=np.argsort(-scores,kind='stable')[:20];targets=np.unique(np.r_[old,new])
  results=[];zero=0
  for i0 in targets:
   i=int(i0)
   delta,x,plant=r.test(kind,i)
   assert delta>=0
   if scores[i]==0:assert delta==0;zero+=1
   results.append((i,delta))
  best=sorted(results,key=lambda a:(-a[1],a[0]));top=[x for x in best if x[1]>0][:5]
  # Full model verification for five selected interventions, with changed data.
  for i,d in top:
   delta,x,plant=r.test(kind,i);ss=r.base.copy();ss[r.orders[plant]]=x;v=c.copy()
   if kind=='calendar':
    v['shift']=c['shift'].copy();v['offsets']=c['offsets'].copy();v['shift'][i]=24
   else:v['supply']=c['supply'].copy();v['supply'][i,:]=v['supply'][i,-1]
   assert verify(v,ss)[0]==sum(r.basecost)-d
  stats[kind]=dict(resources=len(scores),screen_positive=len(positive),screen_zero=len(scores)-len(positive),probes=len(results),zero_probes=zero,positive_effects=sum(d>0 for i,d in results),negative_effects=sum(d<0 for i,d in results),top5=top,full=full,ms=round((time.perf_counter()-st)*1000,2))
 row=dict(n=n,seed=seed,profile=profile,original=z,replayed=sum(r.basecost),setup_ms=round(setup_ms,2),stats=stats,peak_rss_kib=resource.getrusage(resource.RUSAGE_SELF).ru_maxrss)
 print(json.dumps(row),flush=True);return row
if __name__=='__main__':
 rows=[]
 for args in [(5000,10,50,1,'shortage',101,True),(5000,10,50,1,'make-to-order',103,True),(5000,10,50,1,'shortage',109,True),(5000,10,50,1,'make-to-order',113,True),(100000,500,5000,10,'shortage',107,False),(1000000,5000,50000,50,'repetitive',17,False)]:
  rows.append(run(*args));(P/'r08-counterfactual-results.json').write_text(json.dumps(rows,indent=2))
