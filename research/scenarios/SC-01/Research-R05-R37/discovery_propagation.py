import json,time
from pathlib import Path
import numpy as np
from multi_erp_stress import gen,verify
from discovery_bottlenecks import plan,rank,intervene
P=Path(__file__).parent
def propagated(c,s):
 n=c['n'];p=c['p'];end=s+p;mach=c['machine'];rt=c['receipt_ticks'];sup=c['supply'];ids=np.arange(n)
 mat=np.r_[c['mat1'],c['mat2']];q=np.r_[c['q1'],c['q2']];op=np.r_[ids,ids]
 ix=np.lexsort((op,s[op],mat));a=mat[ix];cum=q[ix].cumsum(dtype=np.int64);first=np.r_[0,np.flatnonzero(a[1:]!=a[:-1])+1]
 previous=np.r_[0,cum[first[1:]-1]];need=cum-np.repeat(previous,np.diff(np.r_[first,len(ix)]))
 r=np.argmax(sup[a]>=need[:,None],axis=1);assert np.all(sup[a,r]>=need)
 ready=np.empty(2*n,dtype=np.int64);ready[ix]=rt[r];r1,r2=ready[:n],ready[n:]
 order=np.lexsort((s,mach));pm=np.full(n,-1,dtype=np.int64);same=mach[order[1:]]==mach[order[:-1]];pm[order[1:][same]]=order[:-1][same]
 pred=c['pred'];pe=np.where(pred>=0,end[np.maximum(0,pred)],0);me=np.where(pm>=0,end[np.maximum(0,pm)],0)
 base=np.maximum.reduce([pe,me,c['release']]);t=np.maximum.reduce([base,r1,r2])
 # A heuristic critical-graph sensitivity: downstream late weight apportioned over binding predecessor edges.
 active1=(pred>=0)&(pe==t);active2=(pm>=0)&(me==t)&(pm!=pred);active3=(r1==t)&(r1>0);active4=(r2==t)&(r2>0);release=(c['release']==t)
 count=active1.astype(np.int32)+active2+active3+active4+release
 impact=(c['w']*(end>c['due'])).astype(float)
 for i in np.argsort(s,kind='stable')[::-1]:
  a=impact[i]/max(1,count[i])
  if active1[i]:impact[pred[i]]+=a
  if active2[i]:impact[pm[i]]+=a
 # Estimate exposed delay and propagate downstream sensitivity, not exact marginal derivative.
 m=np.bincount(mach,weights=impact*np.maximum(0,s-t),minlength=c['m'])
 v1=np.maximum(0,r1-np.maximum(base,r2)).astype(float);v2=np.maximum(0,r2-np.maximum(base,r1)).astype(float)
 ties=(r1==r2)&(r1>base);v1[ties]=(r1[ties]-base[ties])/2;v2[ties]=v1[ties]
 q=np.bincount(c['mat1'],weights=impact*v1,minlength=c['k'])+np.bincount(c['mat2'],weights=impact*v2,minlength=c['k'])
 return m,q
def compare(effects,old,new):
 best=sorted(effects,key=lambda r:(-r['delta'],r['resource']))
 truth={r['resource'] for r in best if r['delta']>0};topactual=set([r['resource'] for r in best if r['delta']>0][:5])
 def metrics(a):
  top=[int(i) for i in np.argsort(-a,kind='stable')[:5] if a[i]>0]
  return dict(top=top,overlap=len(set(top)&topactual),positives=len(set(top)&truth),negative=sum(r['delta']<0 for r in effects if r['resource'] in top),predicted=len(top),best_actual_count=len(topactual))
 return dict(old=metrics(old),propagated=metrics(new),best=best[:5])
if __name__=='__main__':
 rows=[]
 prior=json.loads((P/'discovery-bottleneck-probes.json').read_text())
 for profile,seed in [('shortage',101),('make-to-order',103),('shortage',109),('make-to-order',113)]:
  c=gen(5000,10,50,1,profile,seed);s,z=plan(c);old1,old2,*_=rank(c,s);new1,new2=propagated(c,s)
  row=dict(seed=seed,profile=profile,baseline=z)
  for typ,old,new in [('calendar',old1,new1),('material',old2,new2)]:
   prev=next((r for r in prior if r['seed']==seed),None)
   if prev:effects=prev['ranking'][typ]['effects']
   else:
    effects=[]
    for i in range(len(old)):
     _,y=plan(intervene(c,typ,i));effects.append(dict(resource=i,delta=int(z-y)))
   row[typ]=compare(effects,old,new)
  rows.append(row);print(json.dumps(row),flush=True);(P/'discovery-propagation-results.json').write_text(json.dumps(rows,indent=2))
