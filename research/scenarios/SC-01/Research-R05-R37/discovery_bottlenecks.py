import json,time,resource,sys
from pathlib import Path
import numpy as np
from multi_erp_stress import gen,verify,solve
P=Path(__file__).parent
def plan(c):
 s,z,_=solve(c,'EDD');assert verify(c,s)[0]==z;return s,z
def rank(c,s):
 n=c['n'];p=c['p'];w=c['w'].astype(np.int64);end=s+p;mach=c['machine'];H=c['H'];rt=c['receipt_ticks'];sup=c['supply'];k=c['k'];m=c['m']
 # Fixed-plan chronological allocation, with explicit tie order by operation ID.
 ids=np.arange(n);mat=np.r_[c['mat1'],c['mat2']];q=np.r_[c['q1'],c['q2']];op=np.r_[ids,ids]
 ix=np.lexsort((op,s[op],mat));a=mat[ix];cum=np.cumsum(q[ix],dtype=np.int64);first=np.r_[0,np.flatnonzero(a[1:]!=a[:-1])+1];length=np.diff(np.r_[first,len(ix)])
 prev=np.zeros(len(first),dtype=np.int64);prev[1:]=cum[first[1:]-1];need=cum-np.repeat(prev,length)
 ready=np.empty(2*n,dtype=np.int64);r=np.argmax(sup[a]>=need[:,None],axis=1);assert np.all(sup[a,r]>=need);ready[ix]=rt[r];r1,r2=ready[:n],ready[n:]
 order=np.lexsort((s,mach));pr=np.zeros(n,dtype=np.int64);same=mach[order[1:]]==mach[order[:-1]];pr[order[1:][same]]=end[order[:-1][same]]
 pred=c['pred'];pe=np.zeros(n,dtype=np.int64);ok=pred>=0;pe[ok]=end[pred[ok]]
 base=np.maximum.reduce([pr,pe,c['release']]);t=np.maximum.reduce([base,r1,r2])
 off=c['offsets'][mach];shift=c['shift'][mach]
 def cal(t):
  t=np.maximum(t,off);phase=(t-off)%24;return t+np.where(phase+p>shift,24-phase,0)
 actual_floor=cal(t);assert np.all(actual_floor<=s)
 # Local weighted tardiness exposure, not a proof of global marginal benefit.
 def cost(x):return w*np.maximum(0,x+p-c['due'])
 y=cost(s);f=cost(actual_floor)
 v1=f-cost(cal(np.maximum(base,r2)));v2=f-cost(cal(np.maximum(base,r1)))
 # Add ties as shared exposure: one-at-a-time relief can be zero when both materials tie.
 tie=(r1==r2)&(r1>base)
 share=(f-cost(cal(base)))//2
 v1+=np.where(tie,share,0);v2+=np.where(tie,share,0)
 ms=np.bincount(mach,weights=f-cost(t),minlength=m)
 qs=np.bincount(c['mat1'],weights=v1,minlength=k)+np.bincount(c['mat2'],weights=v2,minlength=k)
 # Also expose machine queue waiting; not ranked against calendar-only interventions.
 queue=np.bincount(mach,weights=f-cost(cal(np.maximum.reduce([pe,c['release'],r1,r2]))),minlength=m)
 return ms,qs,queue,dict(unexplained_idle_weighted=int((y-f).sum()),local_floor_weighted=int(f.sum()),total_weighted=int(y.sum()),precedence_edges=int(ok.sum()),machine_sequence_edges=int(same.sum()),material_links=2*n)
def intervene(c,typ,i):
 v=c.copy()
 if typ=='calendar':
  v['shift']=c['shift'].copy();v['offsets']=c['offsets'].copy();v['shift'][i]=24;v['offsets'][i]=0
 else:
  v['supply']=c['supply'].copy();v['supply'][i,:]=v['supply'][i,-1]
 return v
def probe(c,s,z,full):
 ms,qs,queue,stats=rank(c,s);out={}
 for typ,values in [('calendar',ms),('material',qs)]:
  ranked=np.argsort(-values,kind='stable');top=ranked[:5];rng=np.random.default_rng(c['seed']+11);control=rng.choice(ranked[5:],min(5,len(ranked)-5),replace=False) if len(ranked)>5 else []
  targets=ranked if full else np.r_[top,control];effects=[]
  for i in targets:
   v=intervene(c,typ,int(i));_,y=plan(v);effects.append(dict(resource=int(i),local_score=int(values[i]),delta=int(z-y)))
  by={r['resource']:r['delta'] for r in effects};best=sorted(effects,key=lambda r:(-r['delta'],r['resource']))
  actual_top=[r['resource'] for r in best if r['delta']>0][:5]
  out[typ]=dict(probes=len(effects),top5=top.tolist(),best_observed=best[:5],top5_overlap=len(set(top)&set(actual_top)),positive_top5=sum(by[int(i)]>0 for i in top),negative_top5=sum(by[int(i)]<0 for i in top),effects=effects,full_ranking=full)
 return out,stats,queue
if __name__=='__main__':
 rows=[]
 for n,m,k,plants,profile,seed in [(5000,10,50,1,'shortage',101),(5000,10,50,1,'make-to-order',103),(100000,500,5000,10,'shortage',107)]:
  t=time.perf_counter();c=gen(n,m,k,plants,profile,seed);s,z=plan(c);a,stats,_=probe(c,s,z,n==5000)
  row=dict(n=n,seed=seed,profile=profile,baseline=z,ranking=a,stats=stats,elapsed_ms=round((time.perf_counter()-t)*1000,2));rows.append(row);print('PROBE',json.dumps({**row,'ranking':{k:{x:y for x,y in v.items() if x!='effects'} for k,v in a.items()}}),flush=True)
  (P/'discovery-bottleneck-probes.json').write_text(json.dumps(rows,indent=2))
 # Stress analysis of existing million-operation verified EDD plan, no counterfactual causal claim.
 c=gen(1000000,5000,50000,50,'repetitive',17);s=np.load(P/'multi-1000000-EDD-starts.npz')['starts'];z=verify(c,s)[0];t=time.perf_counter();ms,qs,queue,stats=rank(c,s);row=dict(n=c['n'],baseline=z,stats=stats,top_calendar=[(int(i),int(ms[i])) for i in np.argsort(-ms)[:5]],top_material=[(int(i),int(qs[i])) for i in np.argsort(-qs)[:5]],top_machine_queue=[(int(i),int(queue[i])) for i in np.argsort(-queue)[:5]],elapsed_ms=round((time.perf_counter()-t)*1000,2),peak_rss_kib=resource.getrusage(resource.RUSAGE_SELF).ru_maxrss)
 (P/'discovery-million-ranking.json').write_text(json.dumps(row,indent=2));print('MILLION',json.dumps(row),flush=True)
