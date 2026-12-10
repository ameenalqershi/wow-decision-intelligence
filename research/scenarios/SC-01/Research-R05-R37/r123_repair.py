import numpy as np,random,time,json,collections,itertools,math
from pathlib import Path
from r122_bank import Bank,make,queries
from r120_bnb import bits,dom
from r108_diverse import verify
from r113_weighted import cert,check
from ortools.linear_solver import pywraplp
from ortools.sat.python import cp_model
P=Path(__file__).parent
def lp(E,d,seconds=.5):
 s=pywraplp.Solver.CreateSolver('GLOP');s.SetTimeLimit(int(seconds*1000));x={};inc=collections.defaultdict(list)
 for i,a in enumerate(d):
  for j in bits(a):
   v=s.NumVar(0,1,'');x[i,j]=v
   for k in np.flatnonzero(E.A[i,j]):inc[int(k)].append(int(E.A[i,j,k])*v)
  s.Add(sum(x[i,j] for j in bits(a))==1)
 for k,v in inc.items():s.Add(sum(v)<=int(E.b[k]))
 # minimize deterministic random cost to find basic solution
 s.Minimize(sum(((i*17+j*37)%101)*v for (i,j),v in x.items()))
 st=s.Solve()
 if st!=s.OPTIMAL:return None
 z=np.zeros((E.n,E.k))
 for (i,j),v in x.items():z[i,j]=max(0,v.solution_value())
 return z
def repair(E,d,seed,seconds=.8,initial=None):
 rng=np.random.default_rng(seed);A=E.A;B=E.b;n=E.n;ids=np.arange(n);opts=[np.array(bits(v)) for v in d];free=[i for i,a in enumerate(opts) if len(a)>1];scale=np.maximum(B,1).astype(float)
 t=time.perf_counter();best=None;bestv=float('inf');tries=0
 while time.perf_counter()-t<seconds:
  if not tries and initial is not None:p=np.array(initial)
  elif best is not None and tries%3:
   p=best.copy()
   for i in rng.choice(free,min(len(free),max(2,len(free)//8)),replace=False):p[i]=rng.choice(opts[i])
  else:p=np.array([rng.choice(a) for a in opts])
  load=A[ids,p].sum(axis=0);tries+=1
  for step in range(30):
   if np.all(load<=B):return p.tolist(),p.tolist()
   val=float(np.sum(np.maximum(load-B,0)**2/scale**2))
   if val<bestv:bestv=val;best=p.copy()
   changed=0
   for i in rng.permutation(free):
    j=p[i];z=load-A[i,j]+A[i,opts[i]];v=np.sum((np.maximum(z-B,0)/scale)**2,axis=1);a=int(np.argmin(v));q=opts[i][a]
    if v[a]+1e-16<v[np.where(opts[i]==j)[0][0]]:load=z[a];p[i]=q;changed+=1
   if np.all(load<=B):return p.tolist(),p.tolist()
   if not changed:
    # evaluate simultaneous two-coordinate changes in a random neighbourhood
    if not free:break
    selected=rng.choice(free,min(26,len(free)),replace=False)
    moves=[(i,j,A[i,j]-A[i,p[i]]) for i in selected for j in opts[i] if j!=p[i]]
    if len(moves)<2:break
    delta=np.array([a[2] for a in moves]);z=load+delta[:,None,:]+delta[None,:,:]
    score=np.sum((np.maximum(z-B,0)/scale)**2,axis=2);ii=np.array([a[0] for a in moves]);score[ii[:,None]==ii[None,:]]=np.inf
    a,b=np.unravel_index(score.argmin(),score.shape)
    if score[a,b]+1e-16<np.sum((np.maximum(load-B,0)/scale)**2):
     i,j,_=moves[a];p[i]=j;i,j,_=moves[b];p[i]=j;load=z[a,b]
    else:break
   if time.perf_counter()-t>=seconds:break
 return None,None if best is None else best.tolist()
def cpsearch(E,d,hint,seconds=1.5,neighborhood=None):
 m=cp_model.CpModel();x={};inc=collections.defaultdict(list);B=E.b
 for i,a in enumerate(d):
  js=bits(a)
  if neighborhood is not None and i not in neighborhood:js=[hint[i]]
  for j in js:
   v=m.new_bool_var('');x[i,j]=v
   for k in np.flatnonzero(E.A[i,j]):inc[int(k)].append(int(E.A[i,j,k])*v)
   if hint is not None:m.add_hint(v,int(hint[i]==j))
  m.add_exactly_one(x[i,j] for j in js)
 for k,z in inc.items():m.add(sum(z)<=int(B[k]))
 s=cp_model.CpSolver();s.parameters.num_search_workers=1;s.parameters.max_time_in_seconds=seconds;st=s.solve(m)
 if st in (cp_model.OPTIMAL,cp_model.FEASIBLE):
  p=[next(j for j in bits(a) if (i,j) in x and s.value(x[i,j])) for i,a in enumerate(d)]
  return p,'possible'
 return None,'impossible' if st==cp_model.INFEASIBLE else 'unknown'
def classify(E,d,seed,seconds=.65):
 t=time.perf_counter();stats={}
 z=cert(E.c,[set(bits(v)) for v in d],.5)
 if z:return 'impossible','linear',z[0],time.perf_counter()-t
 f=lp(E,d,.6);hint=None if f is None else f.argmax(axis=1).tolist()
 p,h=repair(E,d,seed,seconds,initial=hint)
 if p is not None:return 'possible','repair',p,time.perf_counter()-t
 if h is not None:hint=h
 if hint is not None and E.n>=120:
  # Select operations affecting tight/violated rows, plus randomized neighbourhood diversity.
  r=np.random.default_rng(seed);load=E.A[np.arange(E.n),hint].sum(axis=0);bad=np.maximum(load-E.b,0)
  score=(E.A[np.arange(E.n),hint]*bad).sum(axis=1);free=[i for i,a in enumerate(d) if a.bit_count()>1]
  if free:
   k=min(len(free),65);ordered=sorted(free,key=lambda i:-score[i]);neigh=set(ordered[:k//2]);pool=list(set(free)-neigh);neigh.update(r.choice(pool,min(k-len(neigh),len(pool)),replace=False).tolist())
   p,st=cpsearch(E,d,hint,1,neigh)
   if p is not None:return 'possible','neighborhood',p,time.perf_counter()-t
 p,st=cpsearch(E,d,hint,1.5 if E.n<=250 else 2)
 if p is not None:return 'possible','cp_witness',p,time.perf_counter()-t
 return 'unknown','cp_'+st,None,time.perf_counter()-t
def run():
 prev=json.load(open(P/'r122-hybrid-results.json'));out=[]
 for r in prev:
  n,m,slack=r['n'],r['resources'],r['slack'];c=make(n,m,791+n,slack);ds=list(queries(c,721+n+100000,r['queries']));ids=set()
  for k in ('bank','hybrid'):
   ids.update(a['query'] for a in json.load(open(P/f'r122-{k}-{n}-{slack}-evidence.json')))
  todo=[(j,d) for j,d in enumerate(ds) if j not in ids];assert len(todo)==r['results'].get('unknown',0)
  if not todo:continue
  E=Bank(c);e=[];stats=collections.Counter()
  for j,d in todo:
   st,path,p,ms=classify(E,d,1771+j,.65);stats[st]+=1
   if st=='possible':assert verify(c,p) and all(v>>x&1 for v,x in zip(d,p))
   if st=='impossible':assert check(c,[set(bits(v)) for v in d],p)[0]
   e.append(dict(query=j,domain=d,status=st,path=path,evidence=p,ms=round(ms*1000,2)));print('QUERY',n,j,st,path,round(ms,2),flush=True)
  out.append(dict(n=n,m=m,slack=slack,results=dict(stats),queries=e));(P/'r123-residual-results.json').write_text(json.dumps(out,indent=2))
if __name__=='__main__':run()
