import numpy as np,random,time,json,collections
from pathlib import Path
from r122_bank import Bank,make,queries
from r120_bnb import bits,dom
from r108_diverse import verify
from r113_weighted import cert,check,cp
from ortools.sat.python import cp_model
P=Path(__file__).parent
def witness(E,d,seed,sweeps=12,starts=2):
 r=np.random.default_rng(seed);A=E.A;B=E.b;n=E.n;mask=E.allowed(d);scale=np.maximum(1.,B.astype(float));ids=np.arange(n);opts=[np.flatnonzero(a) for a in mask]
 for s in range(starts):
  p=np.array([r.choice(a) for a in opts]);load=A[ids,p].sum(axis=0)
  for t in range(sweeps):
   if np.all(load<=B):assert verify(E.c,p.tolist());return p.tolist()
   changed=0
   for i in r.permutation(n):
    if len(opts[i])==1:continue
    j=p[i];z=load-A[i,j]+A[i,opts[i]]
    excess=np.maximum(z-B,0)/scale
    costs=(excess**2).sum(axis=1)
    q=int(opts[i][np.argmin(costs)])
    if q!=j and (costs.min()+1e-15<costs[np.flatnonzero(opts[i]==j)[0]]):
     p[i]=q;load+=A[i,q]-A[i,j];changed+=1
   if not changed:
    # escape local minima with a bounded random perturbation, preserve assumptions
    for i in r.choice(n,max(1,n//40),replace=False):
     j=p[i];p[i]=r.choice(opts[i]);load+=A[i,p[i]]-A[i,j]
  if np.all(load<=B):assert verify(E.c,p.tolist());return p.tolist()
 return None
def cp_witness(E,d,seconds=.5):
 m=cp_model.CpModel();x=[];inc=collections.defaultdict(list)
 for i,v in enumerate(d):
  z={j:m.new_bool_var('') for j in bits(v)};x.append(z);m.add_exactly_one(z.values())
  for j,a in z.items():
   for k in np.flatnonzero(E.A[i,j]):inc[int(k)].append(int(E.A[i,j,k])*a)
 for k,a in inc.items():m.add(sum(a)<=int(E.b[k]))
 s=cp_model.CpSolver();s.parameters.num_search_workers=1;s.parameters.max_time_in_seconds=seconds;st=s.solve(m)
 if st in (cp_model.OPTIMAL,cp_model.FEASIBLE):
  p=[next(j for j,v in z.items() if s.value(v)) for z in x];assert verify(E.c,p);return p,'possible'
 return None,'impossible' if st==cp_model.INFEASIBLE else 'unknown'
def run():
 data=json.load(open(P/'r122-bank-results.json'));out=[]
 for old in data['rows']:
  n,m,slack=old['n'],old['resources'],old['slack'];c=make(n,m,791+n,slack);E=Bank(c);ds=list(queries(c,721+n+100000,old['test']));proofs={r['query']:r for r in json.load(open(P/f'r122-bank-{n}-{slack}-evidence.json'))};stats=collections.Counter();ref=collections.Counter();t=time.perf_counter();e=[]
  for j,d in enumerate(ds):
   if j in proofs:
    w=dict(proofs[j]['weights']);assert check(c,[set(bits(v)) for v in d],w)[0];stats['bank_certified']+=1;continue
   p=witness(E,d,831+j,sweeps=8 if n>=250 else 12,starts=2)
   if p is not None:
    assert all(v>>x&1 for v,x in zip(d,p)) and verify(c,p);stats['local_witness']+=1;e.append(dict(query=j,domain=d,witness=p));continue
   # LP separation is independent of the heuristic weight generator.
   if n<=250 or j%4==3:
    z=cert(c,[set(bits(v)) for v in d],.4 if n<=250 else 1)
    if z:
     assert check(c,[set(bits(v)) for v in d],z[0])[0];stats['lp_certified']+=1;e.append(dict(query=j,domain=d,weights=list(z[0].items())));continue
   if n<=120:
    p,st=cp_witness(E,d,.5);ref[st]+=1
    if p is not None:
     assert all(v>>x&1 for v,x in zip(d,p));stats['cp_witness']+=1;e.append(dict(query=j,domain=d,witness=p));continue
   stats['unknown']+=1
  row=dict(n=n,resources=m,slack=slack,queries=len(ds),results=dict(stats),fallback_cp=dict(ref),ms=round((time.perf_counter()-t)*1000,2));out.append(row);print(json.dumps(row),flush=True);(P/'r122-hybrid-results.json').write_text(json.dumps(out,indent=2));(P/f'r122-hybrid-{n}-{slack}-evidence.json').write_text(json.dumps(e,separators=(',',':')))
if __name__=='__main__':run()
