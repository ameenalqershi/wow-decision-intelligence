import numpy as np,time,collections,random,json
from pathlib import Path
from ortools.linear_solver import pywraplp
from r122_bank import Bank,make,queries
from r120_bnb import bits
from r108_diverse import verify
from r113_weighted import check,cp
from r122_hybrid import witness
from r123_repair import repair
P=Path(__file__).parent
def center(E,d,seconds=.4):
 s=pywraplp.Solver.CreateSolver('GLOP');s.SetTimeLimit(int(seconds*1000));z=s.NumVar(-10,1,'margin');x={};inc=collections.defaultdict(list)
 for i,a in enumerate(d):
  for j in bits(a):
   v=s.NumVar(0,1,'');x[i,j]=v
   for k in np.flatnonzero(E.A[i,j]):inc[int(k)].append(int(E.A[i,j,k])*v)
  s.Add(sum(x[i,j] for j in bits(a))==1)
 for k,a in inc.items():s.Add(sum(a)+max(1,int(E.b[k]))*z<=int(E.b[k]))
 s.Maximize(z);st=s.Solve()
 if st!=s.OPTIMAL:return None
 p=np.zeros((E.n,E.k))
 for (i,j),v in x.items():p[i,j]=max(0,v.solution_value())
 for i in range(E.n):
  if p[i].sum()<=0:return None
  p[i]/=p[i].sum()
 return p
def solve(E,d,seed,seconds=.5):
 rng=np.random.default_rng(seed);t=time.perf_counter();A=E.A;B=E.b;ids=np.arange(E.n);opts=[np.array(bits(v)) for v in d];free=[i for i,a in enumerate(opts) if len(a)>1];scale=np.maximum(B,1).astype(float)
 f=center(E,d);best=None;bestv=float('inf');tries=0
 while time.perf_counter()-t<seconds:
  if f is not None and tries==0:p=f.argmax(axis=1)
  elif f is not None and tries%3==1:p=np.array([rng.choice(E.k,p=a) for a in f])
  elif best is not None:
   p=best.copy()
   for i in rng.choice(free,min(len(free),max(2,len(free)//12)),replace=False):p[i]=rng.choice(opts[i])
  else:p=np.array([rng.choice(a) for a in opts])
  load=A[ids,p].sum(axis=0);w=np.ones(len(B));tries+=1
  for step in range(30):
   if np.all(load<=B):return p.tolist()
   score=float(np.maximum(load-B,0).__truediv__(scale).__pow__(2).sum())
   if score<bestv:bestv=score;best=p.copy()
   # Update penalties on violated rows, capped to preserve numerical stability.
   w=np.minimum(32,w+2*(load>B));w/=max(1,w.min())
   for i in rng.permutation(free):
    j=p[i];v=load-A[i,j]+A[i,opts[i]]
    # Dynamic weights plus linear penalty near tight rows to escape coordinate traps.
    z=np.maximum(v-B,0)/scale
    costs=(z*z*w).sum(axis=1);k=int(costs.argmin())
    if costs[k]+1e-16<costs[np.where(opts[i]==j)[0][0]]:p[i]=opts[i][k];load=v[k]
   if np.all(load<=B):return p.tolist()
   if time.perf_counter()-t>seconds:break
 return None
def run():
 out=[]
 for n,m in [(20,10),(60,20),(120,50),(250,100),(1000,200)]:
  c=make(n,m,19001+n,.0);E=Bank(c);stats=collections.Counter();ev=[];t=time.perf_counter()
  for j,d in enumerate(queries(c,19111+n,12)):
   mask=E.allowed(d);w=E.single(mask)
   if w is None:w=E.optimize(mask,45 if n<250 else 25)
   if w is not None:
    q=E.proof(d,w);stats['impossible']+=1;ev.append(dict(query=j,domain=d,weights=list(q.items())));continue
   p=witness(E,d,911+j,sweeps=8,starts=1)
   if p is not None:stats['baseline_witness']+=1
   else:
    p=solve(E,d,701+j,.75 if n<=250 else 1.5)
    if p is not None:stats['new_witness']+=1
   if p is None:stats['unknown']+=1
   else:
    assert verify(c,p) and all(a>>v&1 for a,v in zip(d,p));ev.append(dict(query=j,domain=d,witness=p))
  row=dict(n=n,resources=m,queries=12,results=dict(stats),ms=round((time.perf_counter()-t)*1000,2))
  out.append(row);print(json.dumps(row),flush=True);(P/'r123-heldout-results.json').write_text(json.dumps(out,indent=2));(P/f'r123-heldout-{n}-evidence.json').write_text(json.dumps(ev,separators=(',',':')))
if __name__=='__main__':run()
