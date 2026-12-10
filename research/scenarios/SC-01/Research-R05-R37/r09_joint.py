import json,time,resource,itertools
from pathlib import Path
import numpy as np
from multi_erp_stress import gen,verify
from discovery_bottlenecks import plan
from r08_counterfactual import Replay
P=Path(__file__).parent
def joint(r,plant,targets):
 end=r.ends;p=r.p;pred=r.pred;pm=r.pm;m=r.m;rel=r.rel;r1=r.r1;r2=r.r2;a=r.a;b=r.b;off=r.off;shift=r.shift;w=r.w;d=r.d
 out=[];z=0;targets=set(targets)
 for i0 in r.orders[plant]:
  i=int(i0);j=m[i];t=max(rel[i],end[pred[i]] if pred[i]>=0 else 0,end[pm[i]] if pm[i]>=0 else 0,0 if a[i] in targets else r1[i],0 if b[i] in targets else r2[i])
  t=max(t,off[j]);phase=(t-off[j])%24
  if phase+p[i]>shift[j]:t+=24-phase
  end[i]=t+p[i];out.append(t);z+=w[i]*max(0,end[i]-d[i])
 return r.basecost[plant]-z,np.asarray(out,dtype=np.int64)
def fixture():
 # One operation requires A AND B; both arrive at tick 5; p=2, due=2.
 # Independent exhaustive start feasibility for each intervention.
 def cost(targets):
  for s in range(10):
   if all(s>=(0 if i in targets else 5) for i in (0,1)):return max(0,s+2-2)
 values={str(t):cost(t) for t in [(),(0,),(1,),(0,1)]}
 assert list(values.values())==[5,5,5,0]
 return values
def run(n,m,k,plants,profile,seed):
 c=gen(n,m,k,plants,profile,seed)
 if n==1000000:s=np.load(P/'multi-1000000-EDD-starts.npz')['starts'];z=verify(c,s)[0]
 else:s,z=plan(c)
 st=time.perf_counter();r=Replay(c,s);base=r.base;end=base+c['p'];pred=c['pred'];pm=np.asarray(r.pm)
 pe=np.where(pred>=0,end[np.maximum(pred,0)],0);me=np.where(pm>=0,end[np.maximum(pm,0)],0);other=np.maximum.reduce([pe,me,c['release']]);a=np.asarray(r.r1);b=np.asarray(r.r2)
 ix=np.flatnonzero((a==b)&(a>other));pairs={}
 for i in ix:
  x,y=sorted((int(c['mat1'][i]),int(c['mat2'][i])))
  if x==y:continue
  pairs[(x,y)]=pairs.get((x,y),0)+int(a[i]-other[i])*int(c['w'][i])
 cand=sorted(pairs,key=lambda k:(-pairs[k],k))[:32];out=[]
 for x,y in cand:
  plant=x//(k//plants);assert y//(k//plants)==plant
  one,sx=joint(r,plant,{x});two,sy=joint(r,plant,{y});both,ss=joint(r,plant,{x,y});assert both>=max(one,two)>=0
  assert np.all(ss<=sx) and np.all(ss<=sy)
  for targets,delta,sol in [({x},one,sx),({y},two,sy),({x,y},both,ss)]:
   # Full verification on first three pairs, otherwise verify the affected plant via same full checker on selected candidate below.
   if len(out)<3:
    v=c.copy();v['supply']=c['supply'].copy()
    for i in targets:v['supply'][i,:]=v['supply'][i,-1]
    full=base.copy();full[r.orders[plant]]=sol;assert verify(v,full)[0]==sum(r.basecost)-delta
  out.append(dict(pair=[x,y],individual=[one,two],joint=both,synergy=both-one-two,hidden=one==two==0 and both>0))
 best=sorted(out,key=lambda a:-a['synergy'])[:3]
 for rec in best:
  x,y=rec['pair'];plant=x//(k//plants);delta,ss=joint(r,plant,{x,y});v=c.copy();v['supply']=c['supply'].copy()
  for i in (x,y):v['supply'][i,:]=v['supply'][i,-1]
  full=base.copy();full[r.orders[plant]]=ss;assert verify(v,full)[0]==sum(r.basecost)-delta
 row=dict(n=n,seed=seed,profile=profile,baseline=z,tied_operations=len(ix),candidate_pairs=len(pairs),tested=len(out),positive_synergy=sum(a['synergy']>0 for a in out),hidden_pairs=sum(a['hidden'] for a in out),best=best,elapsed_ms=round((time.perf_counter()-st)*1000,2),peak_rss_kib=resource.getrusage(resource.RUSAGE_SELF).ru_maxrss,results=out)
 print(json.dumps({k:v for k,v in row.items() if k!='results'}),flush=True);return row
if __name__=='__main__':
 rows=[];f=fixture();print('FIXTURE',f,flush=True)
 for args in [(5000,10,50,1,'shortage',101),(100000,500,5000,10,'shortage',107),(1000000,5000,50000,50,'repetitive',17)]:
  rows.append(run(*args));(P/'r09-joint-results.json').write_text(json.dumps(dict(fixture=f,rows=rows),indent=2))
