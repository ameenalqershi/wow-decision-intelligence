import numpy as np,json,time,resource,itertools
from pathlib import Path
from ortools.sat.python import cp_model
P=Path(__file__).parent
# Boolean extensional constraints. Arbitrary numeric variable IDs, no semantic types.
def make(blocks,seed,b=6,h=3):
 rng=np.random.default_rng(seed);n=h+blocks*b;f=[]
 for j in range(blocks):
  local=list(range(h+j*b,h+(j+1)*b))
  # local dense pair constraints, plant all-zero local for every hub state.
  for a,c in itertools.combinations(local,2):
   f.append(((a,c),int(rng.choice([7,11,15]))|1))
  # condition one block variable on hub; all hub assignments allowed except last block's explicit restriction.
  for i in range(b):
   scope=(i%h,local[i],local[(i+1)%b])
   # truth table allows each hub with local zeros; random other rows.
   mask=int(rng.integers(0,256))|1|2
   f.append((scope,mask))
 # enforce one hub state bit; independent unary constraint
 f.append(((0,),1))
 perm=rng.permutation(n);return n,[(tuple(int(perm[i]) for i in vs),mask) for vs,mask in f],perm[:h].tolist()
def infer(n,f,limit=8):
 t=time.perf_counter();deg=np.zeros(n,dtype=np.int64)
 for vs,_ in f:
  for v in vs:deg[v]+=1
 # Identify cutset structurally: high incidence vertices.
 threshold=max(10,int(np.median(deg)*2));cut=np.flatnonzero(deg>threshold).tolist()
 if len(cut)>limit:return dict(status='unknown_cutset',cut=len(cut))
 cset=set(cut);par=list(range(n))
 def root(i):
  while par[i]!=i:par[i]=par[par[i]];i=par[i]
  return i
 for vs,_ in f:
  a=[i for i in vs if i not in cset]
  for j in a[1:]:par[root(j)]=root(a[0])
 groups={}
 for i in range(n):
  if i not in cset:groups.setdefault(root(i),[]).append(i)
 if max(map(len,groups.values()),default=0)>16:return dict(status='unknown_component',largest=max(map(len,groups.values())))
 fac={r:[] for r in groups};cf=[]
 for vs,mask in f:
  local=[i for i in vs if i not in cset]
  if local:fac[root(local[0])].append((vs,mask))
  else:cf.append((vs,mask))
 h=len(cut);W=1<<h;possible_h=np.ones(W,dtype=bool);ci={v:i for i,v in enumerate(cut)}
 H=np.arange(W,dtype=np.int64)
 for vs,mask in cf:
  ids=sum(((H>>ci[v])&1)<<i for i,v in enumerate(vs));possible_h&=((mask>>ids)&1).astype(bool)
 cache=[]
 for r,vs in groups.items():
  k=len(vs);L=np.arange(1<<k,dtype=np.int64);li={v:i for i,v in enumerate(vs)}
  allowed=np.ones((W,len(L)),dtype=bool)
  for scope,mask in fac[r]:
   ids=np.zeros((W,len(L)),dtype=np.int64)
   for i,v in enumerate(scope):ids|=(((H[:,None]>>ci[v])&1) if v in ci else ((L[None,:]>>li[v])&1))<<i
   allowed&=((mask>>ids)&1).astype(bool)
  possible_h&=allowed.any(axis=1);cache.append((vs,allowed,L))
 if not possible_h.any():return dict(status='inconsistent',cut=h,components=len(groups))
 poss=np.zeros((n,2),dtype=bool)
 for v,i in ci.items():
  for a in (0,1):poss[v,a]=np.any(possible_h&(((H>>i)&1)==a))
 for vs,allowed,L in cache:
  ok=allowed[possible_h].any(axis=0)
  for i,v in enumerate(vs):
   for a in (0,1):poss[v,a]=np.any(ok&(((L>>i)&1)==a))
 return dict(status='consistent',cut=h,cut_ids=cut,components=len(groups),largest=max(map(len,groups.values())),world_cut_states=int(possible_h.sum()),certain=int((poss.sum(axis=1)==1).sum()),ambiguous=int((poss.sum(axis=1)==2).sum()),possible=poss,elapsed_ms=round((time.perf_counter()-t)*1000,2))
def oracle(n,f):
 m=cp_model.CpModel();v=[m.new_bool_var('') for _ in range(n)]
 for vs,mask in f:m.add_allowed_assignments([v[i] for i in vs],[[(x>>i)&1 for i in range(len(vs))] for x in range(1<<len(vs)) if mask>>x&1])
 s=cp_model.CpSolver();s.parameters.num_search_workers=1;s.parameters.max_time_in_seconds=2
 out=np.zeros((n,2),bool)
 for i in range(n):
  for a in (0,1):
   m.add_assumption(v[i] if a else v[i].Not());z=s.solve(m);assert z in (cp_model.OPTIMAL,cp_model.INFEASIBLE);out[i,a]=z==cp_model.OPTIMAL;m.clear_assumptions()
 return out
if __name__=='__main__':
 rows=[]
 for b in (10,100,1000,5000):
  n,f,hidden=make(b,77);r=infer(n,f);assert r['status']=='consistent' and set(r['cut_ids'])==set(hidden);p=r.pop('possible')
  # Independent per-variable CP check on smallest case. All-zero assignment witness on every large case.
  assert p[:,0].all() and all(mask&1 for _,mask in f)
  if b==10:assert np.array_equal(p,oracle(n,f))
  r.update(variables=n,constraints=len(f),independent_cp_checks=2*n if b==10 else 0,peak_rss_kib=resource.getrusage(resource.RUSAGE_SELF).ru_maxrss);rows.append(r);print(json.dumps(r),flush=True)
 # dense irreducible clique with no small separator; report unresolved rather than fabricate
 f=[((i,j),15) for i in range(40) for j in range(i+1,40)];r=infer(40,f);assert r['status'].startswith('unknown')
 (P/'r102-cutset.json').write_text(json.dumps(dict(rows=rows,irreducible=r),indent=2));print('irreducible',r)
