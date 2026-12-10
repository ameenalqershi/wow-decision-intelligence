import json,time,random,itertools,collections,math
from pathlib import Path
from ortools.linear_solver import pywraplp
from ortools.sat.python import cp_model
from r108_diverse import gen,PROFILES,verify,brute
P=Path(__file__).parent
def cert(c,d,seconds=2):
 rows,cap,nog=c;keys=list(cap);idx={k:j for j,k in enumerate(keys)};rhs=list(cap.values())+[len(cl)-1 for cl in nog]
 coeff=[[{idx[k]:v for k,v in z.items()} for z in row] for row in rows]
 for k,cl in enumerate(nog,len(keys)):
  for i,a in cl:
   for j in a:coeff[i][j][k]=1
 s=pywraplp.Solver.CreateSolver('GLOP');s.SetTimeLimit(int(seconds*1000))
 w=[s.NumVar(0,1,'') for _ in rhs];s.Add(sum(w)<=1);z=[]
 for i,a in enumerate(d):
  v=s.NumVar(0,s.infinity(),'');z.append(v)
  for j in a:s.Add(v<=sum(w[k]*b for k,b in coeff[i][j].items()))
 s.Maximize(sum(z)-sum(a*b for a,b in zip(w,rhs)))
 st=s.Solve()
 if st!=s.OPTIMAL or s.Objective().Value()<=1e-8:return None
 for scale in (1000000,1000000000):
  a={i:round(v.solution_value()*scale) for i,v in enumerate(w) if round(v.solution_value()*scale)>0}
  g=math.gcd(*a.values()) if a else 1;a={i:v//g for i,v in a.items()}
  ok,margin=check(c,d,a)
  if ok:return a,margin
 return None
def check(c,d,w):
 rows,cap,nog=c;keys=list(cap);n=len(keys)
 if len(d)!=len(rows) or any(not a or not set(a)<=set(range(len(r))) for a,r in zip(d,rows)):return False,0
 if not w or any(type(k)!=int or type(v)!=int or not 0<=k<n+len(nog) or v<=0 for k,v in w.items()):return False,0
 limits=sum(cap[keys[i]]*a if i<n else (len(nog[i-n])-1)*a for i,a in w.items())
 extra=collections.Counter()
 for i,a in w.items():
  if i>=n:
   for op,js in nog[i-n]:
    for j in js:extra[op,j]+=a
 ws={keys[i]:a for i,a in w.items() if i<n}
 L=sum(min(sum(ws.get(k,0)*v for k,v in rows[i][j].items())+extra[i,j] for j in a) for i,a in enumerate(d))
 return L>limits,L-limits
def cp(c,d,seconds=1):
 rows,cap,nog=c;m=cp_model.CpModel();x={(i,j):m.new_bool_var('') for i,a in enumerate(d) for j in a};inc=collections.defaultdict(list)
 for i,a in enumerate(d):
  m.add_exactly_one(x[i,j] for j in a)
  for j in a:
   for k,v in rows[i][j].items():inc[k].append(v*x[i,j])
 for k,z in inc.items():m.add(sum(z)<=cap[k])
 for cl in nog:m.add(sum(x[i,j] for i,a in cl for j in d[i]&a)<=len(cl)-1)
 s=cp_model.CpSolver();s.parameters.num_search_workers=1;s.parameters.max_time_in_seconds=seconds;st=s.solve(m)
 if st==cp_model.INFEASIBLE:return 'impossible'
 if st in (cp_model.OPTIMAL,cp_model.FEASIBLE):
  p=[next(j for j in a if s.value(x[i,j])) for i,a in enumerate(d)];assert verify(c,p);return 'possible'
 return 'unknown'
def make(n,m,seed,kind):
 r=random.Random(seed);keys=[('quota',j) for j in range(m)];rows=[];d=[];caps=[0]*m;seen=set()
 # Random integer vectors, all coordinates positive; no common conversion or interchangeable workload.
 weights=[r.randrange(1,9) for _ in keys]
 for i in range(n):
  while True:
   a=[tuple(r.randrange(1,25) for _ in keys) for _ in range(3)]
   sig=tuple(sorted(a))
   if sig not in seen:seen.add(sig);break
  a.append((0,)*m)
  if kind=='tight':
   chosen=min(a[:3],key=lambda z:sum(v*w for v,w in zip(z,weights)))
  else:chosen=r.choice(a)
  caps=[x+y for x,y in zip(caps,chosen)]
  ix=list(range(4));r.shuffle(ix);rows.append([{k:v for k,v in zip(keys,a[j])} for j in ix]);d.append({j for j,k in enumerate(ix) if k<3} if kind=='tight' or r.random()<.8 else set(range(4)))
 if kind=='tight':caps=[max(0,v-1) for v in caps]
 return (rows,dict(zip(keys,caps)),[]),d
def run():
 out=[];small=[]
 for seed in range(120):
  c,d=make(4+seed%3,3+seed%2,seed+771,'tight' if seed%2 else 'random')
  z=cert(c,d);p=cp(c,d)
  # Exact independent enumeration.
  worlds=sum(verify(c,list(x)) for x in itertools.product(*[sorted(a) for a in d]))
  assert p==('possible' if worlds else 'impossible')
  if z:
   assert not worlds and check(c,d,z[0])[0]
   # negative control: all choices unconstrained has a zero-load witness.
   assert not check(c,[set(range(len(r))) for r in c[0]],z[0])[0]
  small.append(dict(status=p,certified=z is not None))
 print('SMALL',len(small),collections.Counter((r['status'],r['certified']) for r in small),flush=True)
 for n,m in [(20,3),(100,5),(1000,8),(5000,12),(10000,12)]:
  for kind in ('tight','random'):
   c,d=make(n,m,321+n,kind);t=time.perf_counter();z=cert(c,d,seconds=5);ms=(time.perf_counter()-t)*1000
   st=cp(c,d,2) if n<=100 else 'not_run'
   singles=sum(check(c,d,{j:1})[0] for j in range(m))
   if z:assert check(c,d,z[0])[0] and st!='possible'
   row=dict(n=n,resources=m,profile=kind,unique_signatures=n,options=4*n,certified=z is not None,single_row_proofs=singles,proof_resources=len(z[0]) if z else 0,margin=z[1] if z else None,cp=st,ms=round(ms,2));out.append(row);print(json.dumps(row),flush=True)
   (P/'r113-weighted-results.json').write_text(json.dumps(dict(small=small,large=out),indent=2))
if __name__=='__main__':run()
