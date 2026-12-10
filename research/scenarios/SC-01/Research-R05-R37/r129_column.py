import collections,itertools,time,json,random,math
from pathlib import Path
import numpy as np
from ortools.linear_solver import pywraplp
from ortools.sat.python import cp_model
from r127_industrial import make,physical
from r108_diverse import verify
from r120_bnb import dom,bits
from r109_global import fingerprint
P=Path(__file__).parent
def pool(c,d):
 rows,cap,nog=c;keys=list(cap);ix={k:j for j,k in enumerate(keys)};B=list(cap.values());local=collections.defaultdict(list);cross=collections.defaultdict(list)
 for cl in nog:
  by=collections.defaultdict(list)
  for i,a in cl:by[i//3].append((i%3,a))
  if len(by)==1:
   j=next(iter(by));local[j].append(by[j])
  else:
   k=len(B);B.append(len(cl)-1)
   for j,terms in by.items():cross[j].append((k,terms))
 groups=[];cols=[];ind=[];vals=[];owners=[];starts=[0]
 for i in range(0,len(rows),3):
  g=i//3;ids=list(range(i,min(i+3,len(rows))));options=[]
  for p in itertools.product(*(bits(d[j]) for j in ids)):
   if any(all(p[j] in a for j,a in cl) for cl in local[g]):continue
   u=collections.Counter()
   for j,k in zip(ids,p):u.update(rows[j][k])
   if any(v>cap[k] for k,v in u.items()):continue
   z={ix[k]:v for k,v in u.items()}
   for k,terms in cross[g]:
    v=sum(p[j] in a for j,a in terms)
    if v:z[k]=v
   h=len(cols);cols.append((p,z));options.append(h);owners.append(g)
   for k,v in z.items():ind.append(k);vals.append(v)
   starts.append(len(ind))
  if not options:return None
  groups.append(options)
 return groups,cols,np.array(B,dtype=np.int64),np.array(ind,dtype=np.int32),np.array(vals,dtype=np.int64),np.array(starts,dtype=np.int64),np.array(owners,dtype=np.int32)
def integer_master(pool,active,hint,seconds):
 groups,cols,B,*_=pool;M=cp_model.CpModel();x={};inc=collections.defaultdict(list)
 for g,js in enumerate(groups):
  keep=[j for j in js if j in active]
  for j in keep:
   v=M.new_bool_var('');x[j]=v
   for k,a in cols[j][1].items():inc[k].append(a*v)
   if hint is not None:M.add_hint(v,int(j==hint[g]))
  M.add_exactly_one(x[j] for j in keep)
 for k,a in inc.items():M.add(sum(a)<=int(B[k]))
 s=cp_model.CpSolver();s.parameters.num_search_workers=1;s.parameters.max_time_in_seconds=seconds;st=s.solve(M)
 if st in (cp_model.OPTIMAL,cp_model.FEASIBLE):return [v for js in groups for v in cols[next(j for j in js if j in x and s.value(x[j]))][0]],s.status_name(st)
 return None,s.status_name(st)
def solve(c,d,seconds=16,maxrounds=24,seed=1):
 t=time.perf_counter();q=pool(c,d)
 if q is None:return None,dict(status='unknown_empty_pool')
 groups,cols,B,ind,vals,starts,owners=q
 # Phase I LP: one local tuple per job, original global rows plus nonnegative artificial slack.
 S=pywraplp.Solver.CreateSolver('GLOP');obj=S.Objective();obj.SetMinimization()
 eq=[S.Constraint(1,1) for _ in groups];ub=[S.Constraint(-S.infinity(),int(b)) for b in B]
 scale=1/np.maximum(1.,np.minimum(B,30.))
 for k,ct in enumerate(ub):
  v=S.NumVar(0,S.infinity(),'');ct.SetCoefficient(v,-1);obj.SetCoefficient(v,float(scale[k]))
 x={}
 def add(j):
  if j in x:return
  v=S.NumVar(0,S.infinity(),'');x[j]=v;eq[owners[j]].SetCoefficient(v,1)
  for k,a in cols[j][1].items():ub[k].SetCoefficient(v,a)
 # Price every possible tuple without arbitrary per-job cap; only selected ones enter master.
 r=random.Random(seed)
 for js in groups:
  add(min(js,key=lambda j:sum(a*scale[k] for k,a in cols[j][1].items())))
  add(r.choice(js))
 history=[];closed=False;hint=None;proof=None;phase=None
 for step in range(maxrounds):
  remain=seconds-(time.perf_counter()-t)
  if remain<2:break
  S.SetTimeLimit(max(100,int(min(2.5,remain-1)*1000)));st=S.Solve()
  if st!=S.OPTIMAL:break
  phase=obj.Value();price=np.maximum(0,-np.array([ct.dual_value() for ct in ub]));dual=np.array([ct.dual_value() for ct in eq])
  cost=np.add.reduceat(price[ind]*vals,starts[:-1]) if len(ind) and np.all(np.diff(starts)>0) else np.array([sum(price[k]*a for k,a in z.items()) for p,z in cols])
  # exact integer replay of rational nonnegative price certificate; no floating result trusted.
  w=np.rint(price*1000000).astype(np.int64)
  wc=np.add.reduceat(w[ind]*vals,starts[:-1]) if len(ind) and np.all(np.diff(starts)>0) else np.array([sum(int(w[k])*a for k,a in z.items()) for p,z in cols],dtype=np.int64)
  gap=sum(int(wc[js].min()) for js in groups)-sum(int(v)*int(b) for v,b in zip(w,B))
  if gap>0:proof=dict(weights=[int(v) for v in w],margin=gap);closed=True;break
  hint=[max((j for j in js if j in x),key=lambda j:x[j].solution_value()) for js in groups]
  plan=[v for j in hint for v in cols[j][0]]
  history.append(dict(round=step,phase=round(phase,8),columns=len(x)))
  if verify(c,plan):return plan,dict(status='possible',route='lp_integral_or_round',total=len(cols),active=len(x),history=history,ms=round((time.perf_counter()-t)*1000,2))
  if phase<=1e-8:closed=True;break
  added=0
  for g,js in enumerate(groups):
   # add up to 4 columns per pricing round, not a cap on total columns per group
   cand=sorted((j for j in js if j not in x and cost[j]-dual[g]<-1e-8),key=lambda j:cost[j])[:4]
   for j in cand:add(j);added+=1
  if not added:closed=True;break
 if proof:
  return None,dict(status='impossible',certificate=proof,total=len(cols),active=len(x),history=history,ms=round((time.perf_counter()-t)*1000,2))
 # price zero slack LP leaves fractional choices: expand near-best columns to improve integer feasibility.
 if hint is not None:
  for g,js in enumerate(groups):
   for j in sorted(js,key=lambda j:cost[j])[:6]:add(j)
 # integer master may be infeasible on generated columns only: never infer global infeasibility.
 p,st=integer_master(q,set(x),hint,max(.2,seconds-(time.perf_counter()-t)))
 if p is not None:assert verify(c,p)
 return p,dict(status='possible' if p is not None else 'unknown',route='restricted_integer',integer_status=st,phase=phase,closed=closed,total=len(cols),active=len(x),history=history,ms=round((time.perf_counter()-t)*1000,2))
def audit(c,d,pr):
 # independently enumerate raw job choices, preserving every cross-job literal.
 rows,cap,nog=c;keys=list(cap);w=pr['weights'];assert len(w)>=len(keys) and all(type(v)==int and v>=0 for v in w)
 rweight=dict(zip(keys,w));local=collections.defaultdict(list);cross=collections.defaultdict(list);rhs=sum(rweight[k]*b for k,b in cap.items());k=len(keys)
 for cl in nog:
  ids={i//3 for i,a in cl}
  if len(ids)==1:local[next(iter(ids))].append(cl)
  else:
   rhs+=w[k]*(len(cl)-1)
   for i,a in cl:cross[i//3].append((i,a,w[k]))
   k+=1
 assert len(w)==k
 total=0
 for i in range(0,len(rows),3):
  ids=list(range(i,min(i+3,len(rows))));best=None
  for p in itertools.product(*(bits(d[j]) for j in ids)):
   if any(all(p[j-i] in a for j,a in cl) for cl in local[i//3]):continue
   u=collections.Counter()
   for j,k in zip(ids,p):u.update(rows[j][k])
   if any(v>cap[h] for h,v in u.items()):continue
   score=sum(rweight[h]*v for h,v in u.items())+sum(v for j,a,v in cross[i//3] if p[j-i] in a)
   best=score if best is None else min(best,score)
  assert best is not None;total+=best
 return total-rhs==pr['margin'] and total>rhs
def run():
 out=[]
 for n,seed,sec in [(250,2161,10),(1000,2911,20),(1000,18881,20),(10000,11911,22)]:
  c,data,_=make(n,seed);d=dom(c);p,s=solve(c,d,sec,seed=998)
  if p is not None:assert physical(data,p) and verify(c,p)
  if s['status']=='impossible':assert audit(c,d,s['certificate'])
  row=dict(n=n,seed=seed,model=fingerprint(c),**s,witness=p);out.append(row);print({k:v for k,v in row.items() if k not in ('witness','history','certificate')},'history',s.get('history'),flush=True);(P/'r129-column-results.json').write_text(json.dumps(out,separators=(',',':')))
if __name__=='__main__':run()
