import json,time,sys,resource
from pathlib import Path
import numpy as np
from ortools.sat.python import cp_model
from multi_erp_stress import gen,verify
P=Path(__file__).parent
def optimize(c,s,round_id,seconds=3):
 n=c['n'];p=c['p'];w=c['w'];d=c['due'];machine=c['machine'];m=c['m'];k=c['k'];R=len(c['receipt_ticks']);rt=c['receipt_ticks'];H=int((s+p).max());obj=(w.astype(np.int64)*np.maximum(0,s+p-d));ord_cost=obj.reshape(-1,4).sum(axis=1)
 # Select late orders in a single independent plant, plus blockers on their machines.
 plants=c['plants'];eligible=np.arange(len(ord_cost));plant_cost=np.bincount(eligible%plants,weights=ord_cost,minlength=plants);plant=int(np.argsort(-plant_cost)[round_id%plants])
 ids=eligible[eligible%plants==plant];rank=ids[np.argsort(-ord_cost[ids],kind='stable')]
 if plants==1:rank=rank[round_id*8:]
 seeds=rank[:10];chosen=set(map(int,seeds))
 for o in seeds:
  for i in range(4*int(o),4*int(o)+4):
   peers=np.flatnonzero((machine==machine[i])&(s<s[i])&(s+p>=max(0,s[i]-48)))
   for q in peers[np.argsort(-s[peers])[:3]]:chosen.add(int(q)//4)
 chosen=sorted(chosen,key=lambda o:(o not in set(seeds),-int(ord_cost[o]),o))[:36]
 move=np.array([4*o+j for o in chosen for j in range(4)],dtype=np.int64)
 mask=np.ones(n,dtype=bool);mask[move]=False
 model=cp_model.CpModel();sv={};ev={};lv={};ints={};fixed_used=np.zeros((k,R),dtype=np.int64)
 fixed=np.flatnonzero(mask);period=np.searchsorted(rt,s[fixed],side='right')-1
 np.add.at(fixed_used,(c['mat1'][fixed],period),c['q1'][fixed]);np.add.at(fixed_used,(c['mat2'][fixed],period),c['q2'][fixed]);residual=c['supply']-fixed_used.cumsum(axis=1);assert np.all(residual>=0)
 for i0 in move:
  i=int(i0);a=int(machine[i]);pi=int(p[i]);lo=int(c['release'][i]);o=int(c['offsets'][a]);shift=int(c['shift'][a])
  intervals=[]
  for t in range(o,H+1,24):
   l=max(lo,t);u=min(H-pi,t+shift-pi)
   if l<=u:intervals.append([l,u])
  assert intervals
  x=model.new_int_var_from_domain(cp_model.Domain.from_intervals(intervals),f's{i}');y=model.new_int_var(0,H,f'e{i}');model.add(y==x+pi)
  sv[i]=x;ev[i]=y;lv[i]=model.new_int_var(0,H,f'T{i}');model.add_max_equality(lv[i],[0,y-int(d[i])]);ints.setdefault(a,[]).append(model.new_fixed_size_interval_var(x,pi,f'i{i}'))
  model.add_hint(x,int(s[i]));model.add_hint(y,int(s[i]+p[i]));model.add_hint(lv[i],max(0,int(s[i]+p[i]-d[i])))
  if i%4:model.add(sv[i]>=ev[i-1])
 for a,arr in ints.items():
  ix=fixed[machine[fixed]==a];ix=ix[np.argsort(s[ix])]
  merged=[]
  for i in ix:
   l=int(s[i]);r=int(s[i]+p[i])
   if merged and l==merged[-1][1]:merged[-1][1]=r
   else:merged.append([l,r])
  arr.extend(model.new_fixed_size_interval_var(l,r-l,f'f{a}_{l}') for l,r in merged);model.add_no_overlap(arr)
 mat={}
 for i0 in move:
  i=int(i0)
  for a,q in [(int(c['mat1'][i]),int(c['q1'][i])),(int(c['mat2'][i]),int(c['q2'][i]))]:
   mat.setdefault(a,[]).append((i,q))
 for a,items in mat.items():
  for j,t in enumerate(rt[1:]):
   expr=[]
   for i,q in items:
    b=model.new_bool_var(f'b{a}_{j}_{i}');model.add(sv[i]<int(t)).only_enforce_if(b);model.add(sv[i]>=int(t)).only_enforce_if(b.Not());model.add_hint(b,int(s[i]<t));expr.append(q*b)
   model.add(sum(expr)<=int(residual[a,j]))
  model.add(sum(q for i,q in items)<=int(residual[a,-1]))
 local=sum(int(w[i])*lv[int(i)] for i in move);before=int(obj[move].sum());model.add(local<=before);model.minimize(local)
 solver=cp_model.CpSolver();solver.parameters.num_search_workers=1;solver.parameters.max_time_in_seconds=seconds;solver.parameters.random_seed=1
 t=time.perf_counter();status=solver.solve(model);ms=(time.perf_counter()-t)*1000
 z0=verify(c,s)[0];z=z0;candidate=s.copy()
 if status in (cp_model.OPTIMAL,cp_model.FEASIBLE):
  for i in move:candidate[i]=solver.value(sv[int(i)])
  z=verify(c,candidate)[0];assert z<=z0
  assert z0-z==before-round(solver.objective_value)
 return candidate,dict(n=n,round=round_id,plant=plant,movable_ops=len(move),status=solver.status_name(status),before=z0,after=z,improvement=z0-z,local_before=before,local_bound=solver.best_objective_bound,solve_ms=round(ms,2),variables=len(model.proto.variables),peak_rss_kib=resource.getrusage(resource.RUSAGE_SELF).ru_maxrss)
if __name__=='__main__':
 rows=[];original=json.loads((P/'multi-erp-stress-results.json').read_text());improved=json.loads((P/'lag-improved-schedules.json').read_text())
 for r in original:
  if r['mode']!='EDD' or r['n'] not in [5000,10000,50000,1000000]:continue
  n=r['n'];best=min([x for x in improved if x['n']==n],key=lambda x:x['objective']);c=gen(n,r['machines'],r['materials'],r['plants'],r['profile'],r['seed']);s=np.load(P/f'improve-{n}-{best["mode"]}.npz')['starts'];assert verify(c,s)[0]==best['objective']
  for it in range(2):
   s,rec=optimize(c,s,it,2.0);rows.append(rec);print(json.dumps(rec),flush=True);(P/'lns-stress-results.json').write_text(json.dumps(rows,indent=2))
  np.savez_compressed(P/f'lns-{n}-starts.npz',starts=s)
