import json,time,collections,random,itertools,math
from pathlib import Path
from ortools.linear_solver import pywraplp
from r108_diverse import gen,PROFILES,brute
P=Path(__file__).parent
def indexed(c):
 rows,cap,nog=c;d=[set(range(len(r))) for r in rows];owner=collections.defaultdict(set);proof=[];checks=0
 for i,r in enumerate(rows):
  for z in r:
   for k in z:owner[k].add(i)
 while all(d):
  before=sum(map(len,d))
  for k,ids in owner.items():
   mn={i:min(rows[i][j].get(k,0) for j in d[i]) for i in ids};lb=sum(mn.values())
   if lb>cap[k]:proof.append(('overload',k));return d,proof,True
   bad=[(i,j) for i in ids for j in d[i] if lb-mn[i]+rows[i][j].get(k,0)>cap[k]]
   if bad:
    proof.append(('capacity',k,bad))
    for i,j in bad:d[i].remove(j)
    if not all(d):return d,proof,True
  for ix,cl in enumerate(nog):
   for i,a in cl:
    if all(d[j]<=b for j,b in cl if j!=i):
     bad=sorted(d[i]&a)
     if bad:proof.append(('nogood',ix,i,bad));d[i].difference_update(bad)
     if not d[i]:return d,proof,True
  if before==sum(map(len,d)):break
 return d,proof,False
def lp_cert(c,d,forced=None):
 # Optimize a separating nonnegative combination of all resource and nogood inequalities.
 # Exact verifier uses original integer coefficients and never trusts LP float infeasibility.
 rows,cap,nog=c;s=pywraplp.Solver.CreateSolver('GLOP');s.SetTimeLimit(800)
 keys=list(cap);limits=[cap[k] for k in keys]+[len(cl)-1 for cl in nog]
 weights=[s.NumVar(0,1,'') for _ in limits];s.Add(sum(weights)<=1)
 rid={k:j for j,k in enumerate(keys)};coeff=[[{rid[k]:v for k,v in z.items()} for z in r] for r in rows]
 for j,cl in enumerate(nog,len(keys)):
  for i,a in cl:
   for v in a:coeff[i][v][j]=1
 dom=[set(a) for a in d]
 if forced is not None:dom[forced[0]]={forced[1]}
 z=[]
 for i,a in enumerate(dom):
  t=s.NumVar(-s.infinity(),s.infinity(),'');z.append(t)
  for v in a:s.Add(t<=sum(weights[k]*b for k,b in coeff[i][v].items()))
 s.Maximize(sum(z)-sum(x*y for x,y in zip(weights,limits)))
 if s.Solve()!=s.OPTIMAL or s.Objective().Value()<1e-8:return None
 # Scale into integer proof, no floating point used by verifier.
 w=[max(0,round(x.solution_value()*1000000)) for x in weights]
 return {i:v for i,v in enumerate(w) if v}
def check_cert(c,d,w,forced=None):
 rows,cap,nog=c;keys=list(cap);n=len(keys)
 if not w or any(type(i)!=int or type(v)!=int or i<0 or i>=n+len(nog) or v<=0 for i,v in w.items()):return False,0
 resource={keys[i]:v for i,v in w.items() if i<n};rhs=sum(cap[k]*v for k,v in resource.items())+sum((len(nog[i-n])-1)*v for i,v in w.items() if i>=n)
 extra=collections.defaultdict(int)
 for i,v in w.items():
  if i>=n:
   for op,a in nog[i-n]:
    for j in a:extra[op,j]+=v
 total=0
 for i,a in enumerate(d):
  a={forced[1]} if forced is not None and forced[0]==i else a
  if not a:return False,0
  total+=min(sum(resource.get(k,0)*v for k,v in rows[i][j].items())+extra[i,j] for j in a)
 return total>rhs,total-rhs
def fixture(n,kind):
 # Dense common capacity: all operations choose one of two coupled weighted resource profiles.
 # Base n-1 operations have a feasible solution, forcing target consumes too much combined capacity.
 rows=[[{'A':2,'B':0},{'A':0,'B':2}] for _ in range(n)]
 if kind=='joint':
  rows[0].append({'A':2,'B':2});cap={'A':n,'B':n}
 else:
  # Integer parity: capacities sum to 2n; each individual contribution even, odd A bound.
  cap={'A':n-1,'B':n+1}
 return rows,cap,[]
def run():
 out=[];t=time.perf_counter()
 for n in (4,20,100,1000):
  c=fixture(n,'joint');d,_,bad=indexed(c);assert not bad and 2 in d[0]
  w=lp_cert(c,d,(0,2));assert w is not None
  ok,margin=check_cert(c,d,w,(0,2));assert ok
  assert not check_cert(c,d,{},(0,2))[0] and not check_cert(c,d,{0:-1},(0,2))[0]
  # Removing one coefficient should invalidate this joint certificate.
  for i in w:assert not check_cert(c,d,{j:v for j,v in w.items() if i!=j},(0,2))[0]
  if n==4:assert (0,2) not in brute(c)[1]
  row=dict(profile='dense_joint_capacity',n=n,density=1.0,proof=w,margin=margin,verified=True);out.append(row);print(json.dumps(row),flush=True)
 # LP cannot prove pure integer infeasibility; exact enumeration validates that limit.
 c=fixture(4,'parity');d,_,bad=indexed(c);assert not bad and lp_cert(c,d) is None and brute(c)[0]==0
 for k,profile in enumerate(PROFILES):
  c=gen(24,9200+k,profile);d,_,bad=indexed(c);assert not bad
  # deterministic sample of up to four remaining options per dense profile, not a full scan.
  rng=random.Random(k);targets=rng.sample([(i,j) for i,a in enumerate(d) for j in a],4);found=0
  for x in targets:
   w=lp_cert(c,d,x)
   if w is not None:assert check_cert(c,d,w,x)[0];found+=1
  out.append(dict(profile=profile,n=24,queries=4,certified=found))
 (P/'r108-joint-certs.json').write_text(json.dumps(dict(rows=out,parity_lp_limit=True,ms=round((time.perf_counter()-t)*1000,2)),indent=2))
 print('DONE',len(out),round((time.perf_counter()-t)*1000,2),flush=True)
if __name__=='__main__':run()
