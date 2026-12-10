import json,time,resource,bisect,sys,collections
from pathlib import Path
import numpy as np
from multi_erp_stress import gen,verify,solve
P=Path(__file__).parent
def routing(c,seed):
 n=c['n'];rng=np.random.default_rng(seed);ix=rng.permutation(n)
 # Only routing facts, not pred, are exposed to reconstruction.
 ids=c['ids'][ix];order=c['order'][ix];stage=c['stage'][ix]
 s=np.lexsort((stage,order));ids=ids[s];order=order[s];stage=stage[s]
 out=np.full(n,-1,dtype=np.int64);same=order[1:]==order[:-1]
 assert np.all(stage[1:][same]==stage[:-1][same]+1)
 out[ids[1:][same]]=ids[:-1][same]
 return out
def topo(pred):
 n=len(pred);ids=np.flatnonzero(pred>=0);assert np.all(pred[ids]<n)
 # Compact reverse adjacency with O(n+e) memory. No quadratic shared-resource graph.
 child=ids[np.argsort(pred[ids],kind='stable')];counts=np.bincount(pred[ids],minlength=n);off=np.r_[0,counts.cumsum()].tolist()
 pr=pred.tolist();ch=child.tolist();queue=np.flatnonzero(pred<0).tolist();i=0
 while i<len(queue):
  v=queue[i];i+=1;queue.extend(ch[off[v]:off[v+1]])
 residual=np.ones(n,dtype=bool);residual[queue]=False
 # For a single predecessor per vertex, following the predecessor in the residual identifies exact cycle members.
 done=np.zeros(n,dtype=bool);cycles=[]
 for v in np.flatnonzero(residual):
  if done[v]:continue
  path=[];pos={};u=int(v)
  while u>=0 and residual[u] and not done[u] and u not in pos:
   pos[u]=len(path);path.append(u);u=pr[u]
  if u in pos:cycles.append(sorted(path[pos[u]:]))
  done[path]=True
 return queue,cycles,int(residual.sum())
def detect(c,hard):
 n=c['n'];m=c['m'];k=c['k'];p=c['p'];pred=c['pred'];H=c['H'];rt=c['receipt_ticks'];sup=c['supply'];mach=c['machine'];shift=c['shift'];off=c['offsets']
 order,cycles,blocked=topo(pred)
 demand=np.zeros(k,dtype=np.int64);np.add.at(demand,c['mat1'],c['q1']);np.add.at(demand,c['mat2'],c['q2'])
 stock=np.flatnonzero(demand>sup[:,-1]);bad=np.flatnonzero(p>shift[mach])
 # Individual release from each material, with explicit handling for insufficient stock.
 a=sup[c['mat1']]>=c['q1'][:,None];b=sup[c['mat2']]>=c['q2'][:,None]
 ready=np.maximum.reduce([c['release'].astype(np.int64),rt[a.argmax(axis=1)],rt[b.argmax(axis=1)],off[mach]])
 ready[~a.any(axis=1)|~b.any(axis=1)]=H+1
 pp=p.tolist();pr=pred.tolist();rr=ready.tolist();mm=mach.tolist();oo=off.tolist();sh=shift.tolist();es=[H+1]*n;ef=[H+1]*n
 for i in order:
  t=rr[i];j=pr[i]
  if j>=0:t=max(t,ef[j])
  o=oo[mm[i]];q=sh[mm[i]]
  if pp[i]>q or t>H:continue
  phase=(t-o)%24
  if phase+pp[i]>q:t+=24-phase
  es[i]=t;ef[i]=t+pp[i]
 # Backward propagation from HARD deadlines only, not soft due dates.
 latest=np.minimum(hard,H).astype(np.int64).tolist()
 for i in reversed(order):
  j=pr[i]
  if j>=0:latest[j]=min(latest[j],latest[i]-pp[i])
 es=np.asarray(es,dtype=np.int64);ef=np.asarray(ef,dtype=np.int64);latest=np.asarray(latest,dtype=np.int64)
 # Report explicit hard commitments, not every downstream symptom.
 deadline=np.flatnonzero((hard<H)&(ef>hard))
 # Necessary workload by latest finish: resource capacity in [0,d).
 # Use only operations with an active hard commitment or its propagated ancestors.
 active=np.flatnonzero(latest<H)
 mx=[];material=[]
 if len(active):
  ix=active[np.lexsort((latest[active],mach[active]))]
  # Prefix workload scan per machine.
  groups=np.split(ix,np.flatnonzero(np.diff(mach[ix]))+1)
  for g in groups:
   if not len(g):continue
   j=int(mach[g[0]]);ds=np.maximum(0,latest[g]);x=np.maximum(0,ds-off[j]);cap=x//24*shift[j]+np.minimum(shift[j],x%24)
   load=p[g].astype(np.int64).cumsum();viol=np.flatnonzero(load>cap)
   if len(viol):
    v=int(viol[np.argmax((load-cap)[viol])]);mx.append(dict(machine=j,deadline=int(ds[v]),required=int(load[v]),capacity=int(cap[v]),operations=g[:v+1].tolist()))
  # All jobs whose latest start precedes receipt time must consume before receipt.
  last_start=latest-p
  for t in rt[1:]:
   sel=active[last_start[active]<t];used=np.zeros(k,dtype=np.int64)
   np.add.at(used,c['mat1'][sel],c['q1'][sel]);np.add.at(used,c['mat2'][sel],c['q2'][sel])
   cap=sup[:,np.searchsorted(rt,t,side='left')-1]
   for j in np.flatnonzero(used>cap):
    material.append(dict(material=int(j),before=int(t),required=int(used[j]),available=int(cap[j])))
 return dict(cycles=cycles,blocked=blocked,stock_short=stock.tolist(),calendar_bad=bad.tolist(),hard_deadline=deadline.tolist(),machine_prefix=mx,material_prefix=material),ef
def fixture():
 # Two jobs, both individually feasible; combined machine demand impossible by tick 4.
 c=dict(n=2,m=1,k=2,H=20,p=np.array([3,3]),pred=np.array([-1,-1]),machine=np.array([0,0]),offsets=np.array([0]),shift=np.array([24]),release=np.array([0,0]),mat1=np.array([0,0]),mat2=np.array([1,1]),q1=np.array([1,1]),q2=np.array([1,1]),receipt_ticks=np.array([0,5]),supply=np.array([[2,2],[2,2]]))
 h=np.array([4,4]);a,_=detect(c,h);assert a['machine_prefix'][0]['required']==6 and a['machine_prefix'][0]['capacity']==4 and not a['hard_deadline']
 # Two different machines; initial stock suffices for either job separately, but not both.
 c=c.copy();c.update(m=2,machine=np.array([0,1]),offsets=np.array([0,0]),shift=np.array([24,24]),supply=np.array([[1,2],[2,2]]))
 b,_=detect(c,h);assert not b['machine_prefix'] and not b['hard_deadline'] and b['material_prefix']==[dict(material=0,before=5,required=2,available=1)]
 return [a,b]
def score(expected,actual):
 e=set(expected);a=set(actual);return dict(tp=len(e&a),fp=len(a-e),fn=len(e-a),precision=len(e&a)/len(a) if a else None,recall=len(e&a)/len(e) if e else None)
def run(n,m,k,plants,profile,seed):
 c=gen(n,m,k,plants,profile,seed);H=c['H'];st=time.perf_counter()
 reconstructed=routing(c,seed+99);rel=score(np.flatnonzero(c['pred']>=0).tolist(),np.flatnonzero((reconstructed>=0)&(reconstructed==c['pred'])).tolist());assert np.array_equal(reconstructed,c['pred'])
 # Validate missing and duplicate route stage as ambiguous rather than infer unconditionally.
 assert len(np.unique(c['ids']))==n
 base,ef=detect(c,np.full(n,H,dtype=np.int64));assert not any(base[x] for x in ('cycles','stock_short','calendar_bad','hard_deadline','machine_prefix','material_prefix'))
 rng=np.random.default_rng(seed+700);ch=rng.choice(n//4,60,replace=False);cy=ch[:20]*4;dead=ch[20:40]*4;bad=ch[40:60]*4
 # independent injected cases, so derived side effects cannot inflate false positives
 out={}
 v=c.copy();v['pred']=c['pred'].copy();v['pred'][cy]=cy+3
 a,_=detect(v,np.full(n,H,dtype=np.int64));exp=sorted([list(range(int(i),int(i)+4)) for i in cy]);assert sorted(a['cycles'])==exp and a['blocked']==80
 out['cycle_nodes']=score([i for g in exp for i in g],[i for g in a['cycles'] for i in g])
 v=c.copy();v['supply']=c['supply'].copy();target=rng.choice(np.flatnonzero(v['supply'][:,-1]>0),20,replace=False);v['supply'][target,-1]-=1
 a,_=detect(v,np.full(n,H,dtype=np.int64));out['stock_short']=score(target.tolist(),a['stock_short'])
 v=c.copy();v['p']=c['p'].copy();v['p'][bad]=c['shift'][c['machine'][bad]]+1
 a,_=detect(v,np.full(n,H,dtype=np.int64));out['calendar_bad']=score(bad.tolist(),a['calendar_bad'])
 h=np.full(n,H,dtype=np.int64);h[dead]=ef[dead]-1
 a,_=detect(c,h);out['hard_deadline']=score(dead.tolist(),a['hard_deadline'])
 # route, machine and material incidence relationships are derived from authoritative keys.
 row=dict(n=n,m=m,k=k,plants=plants,profile=profile,seed=seed,routing_edges=int(np.sum(reconstructed>=0)),routing=rel,resource_incidence_edges=3*n,clean_conflict_alerts=0,tests=out,elapsed_ms=round((time.perf_counter()-st)*1000,2),peak_rss_kib=resource.getrusage(resource.RUSAGE_SELF).ru_maxrss)
 print(json.dumps(row),flush=True);return row
if __name__=='__main__':
 print('PREFIX_FIXTURES',json.dumps(fixture()),flush=True)
 rows=[]
 for args in [(5000,10,50,1,'repetitive',31),(100000,500,5000,10,'shortage',47),(1000000,5000,50000,50,'make-to-order',83)]:
  rows.append(run(*args));(P/'discovery-conflict-results.json').write_text(json.dumps(rows,indent=2))
