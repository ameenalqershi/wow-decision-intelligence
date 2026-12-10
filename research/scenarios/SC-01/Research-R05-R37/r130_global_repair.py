import numpy as np, collections, time, json, random, math
from pathlib import Path
from r129_column import pool
from r127_industrial import make,physical
from r108_diverse import verify
from r120_bnb import dom
from r109_global import fingerprint
from ortools.sat.python import cp_model
P=Path(__file__).parent
def search(c,d,seconds=10,seed=1):
 t=time.perf_counter();groups,cols,B,ind,vals,starts,owners=pool(c,d);rng=np.random.default_rng(seed);n=len(groups);m=len(B)
 # Dense only on the small 1000-operation problem; explicit memory budget.
 if len(cols)*m>80_000_000:return None,dict(status='unknown_memory')
 A=np.zeros((len(cols),m),dtype=np.int16)
 for j,(p,z) in enumerate(cols):
  for k,v in z.items():
   assert v<=32767;A[j,k]=v
 groups=[np.array(js,dtype=np.int64) for js in groups]
 order=rng.permutation(n);load=np.zeros(m,dtype=np.int64);p=np.zeros(n,dtype=np.int64);scale=np.maximum(1,np.minimum(B,30)).astype(float)
 for g in order:
  js=groups[g];z=A[js];new=np.maximum(load+z-B,0)/scale
  k=np.argmin(np.sum(new*new,axis=1)+.003*np.sum(z/np.maximum(1,B-load),axis=1))
  p[g]=js[k];load+=A[p[g]]
 width=np.zeros(m,dtype=np.int64)
 for js in groups:width=np.maximum(width,A[js].max(axis=0)-A[js].min(axis=0))
 best=p.copy();vbest=float('inf');step=0;last=0;tab=np.zeros(len(cols),dtype=np.int64);w=np.ones(m);initial=int(np.count_nonzero(load>B));restarts=0
 while time.perf_counter()-t<seconds:
  excess=np.maximum(load-B,0)/scale;v=float(excess@excess)
  if v<vbest-1e-12:best=p.copy();vbest=v;last=step
  if v==0:
   q=[x for j in p for x in cols[j][0]];assert verify(c,q);return q,dict(status='possible',steps=step,restarts=restarts,initial_overloads=initial,ms=round((time.perf_counter()-t)*1000,2))
  if step-last>max(150,n):
   p=best.copy();ids=rng.choice(n,max(1,n//25),replace=False)
   for g in ids:p[g]=rng.choice(groups[g])
   load=A[p].sum(axis=0,dtype=np.int64);tab[:]=0;w[:]=1;last=step;restarts+=1
  if step%25==0:w=np.maximum(1,np.minimum(w+.7*(load>B),40)*.995)
  bad=np.flatnonzero(load>B);k=int(rng.choice(bad))
  eligible=np.flatnonzero(A[p,k]>0)
  if len(eligible)==0:break
  pick=rng.choice(eligible,min(30,len(eligible)),replace=False)
  js=np.concatenate([groups[g] for g in pick]);own=owners[js]
  near=np.flatnonzero(load+width>B)
  z=np.maximum(load[near]-B[near]+A[np.ix_(js,near)].astype(np.int64)-A[np.ix_(p[own],near)],0)/scale[near]
  raw=(z*z).sum(axis=1);score=(z*z*w[near]).sum(axis=1)
  score[(js==p[own])|((tab[js]>step)&(raw>=vbest-1e-12))]=np.inf
  if not np.isfinite(score).any():tab[:]=0;step+=1;continue
  h=int(np.argmin(score+rng.random(len(score))*1e-10));g=int(own[h]);j=int(js[h]);old=p[g];p[g]=j;load+=A[j].astype(np.int64)-A[old];tab[old]=step+int(rng.integers(5,20));step+=1
 p=best;load=A[p].sum(axis=0,dtype=np.int64);bad=np.flatnonzero(load>B)
 if not len(bad):
  q=[x for j in p for x in cols[j][0]];assert verify(c,q);return q,dict(status='possible',steps=step,ms=round((time.perf_counter()-t)*1000,2))
 # Exact neighborhood keeps all possible columns for selected jobs.
 attempts=[]
 for z in range(3):
  ids=set()
  for k in bad:
   a=np.flatnonzero(A[p,k]>0);ids.update(map(int,rng.choice(a,min(len(a),3+z*2),replace=False)))
  more=sorted(set(range(n))-ids);ids.update(map(int,rng.choice(more,min(len(more),20+z*15),replace=False)))
  fixed=load-A[p[list(ids)]].sum(axis=0,dtype=np.int64)
  if np.any(fixed>B):continue
  M=cp_model.CpModel();x={};inc=collections.defaultdict(list)
  for g in sorted(ids):
   for j in groups[g]:
    a=M.new_bool_var('');x[j]=a;M.add_hint(a,int(j==p[g]))
    for k,v in cols[j][1].items():inc[k].append(v*a)
   M.add_exactly_one(x[j] for j in groups[g])
  for k,a in inc.items():M.add(sum(a)<=int(B[k]-fixed[k]))
  s=cp_model.CpSolver();s.parameters.num_search_workers=1;s.parameters.max_time_in_seconds=2;st=s.solve(M);attempts.append(dict(jobs=len(ids),vars=len(x),status=s.status_name(st)))
  if st in (cp_model.OPTIMAL,cp_model.FEASIBLE):
   for g in ids:p[g]=next(j for j in groups[g] if s.value(x[j]))
   q=[x for j in p for x in cols[j][0]];assert verify(c,q);return q,dict(status='possible',route='lns',steps=step,initial_overloads=initial,best_overloads=len(bad),attempts=attempts,ms=round((time.perf_counter()-t)*1000,2))
 return None,dict(status='unknown',steps=step,initial_overloads=initial,best_overloads=len(bad),best_excess=int(np.maximum(load-B,0).sum()),attempts=attempts,ms=round((time.perf_counter()-t)*1000,2))
def run():
 out=[]
 for n,seed in [(250,2161),(1000,2911),(1000,18881),(1000,29333)]:
  c,data,_=make(n,seed);p,s=search(c,dom(c),8 if n==250 else 12,998)
  if p is not None:assert physical(data,p) and verify(c,p)
  row=dict(n=n,seed=seed,model=fingerprint(c),witness=p,**s);out.append(row);print({k:v for k,v in row.items() if k!='witness'},flush=True);(P/'r130-global-repair-results.json').write_text(json.dumps(out,separators=(',',':')))
if __name__=='__main__':run()
