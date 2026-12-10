import json,time,random,collections,math,resource
from pathlib import Path
from ortools.sat.python import cp_model
from r106_dense import gen,flow,MDD,oracle,Limit
from r106_trades import trades
P=Path(__file__).parent
def model_base(o,c,m,k,seconds=2):
 mod=cp_model.CpModel();rs=[[] for _ in c];ls=[]
 for opts in o:
  a=[]
  for u,v in opts:
   x=mod.new_bool_var('');a.append(x);rs[u].append(x)
   if k:rs[m+v].append(x)
  mod.add_exactly_one(a);ls.append(a)
 for r,z in zip(rs,c):mod.add(sum(r)<=z)
 s=cp_model.CpSolver();s.parameters.num_search_workers=1;s.parameters.max_time_in_seconds=seconds
 st=s.solve(mod)
 if st==cp_model.INFEASIBLE:return 'inconsistent',None
 if st not in (cp_model.OPTIMAL,cp_model.FEASIBLE):return 'unknown',None
 return 'consistent',[next(p for p,x in zip(o[i],a) if s.value(x)) for i,a in enumerate(ls)]
def assignment(rows,cap):
 from ortools.graph.python import max_flow
 n=len(rows);m=len(cap);g=max_flow.SimpleMaxFlow();src=n+m;sink=src+1;arcs=[]
 for i,r in enumerate(rows):
  g.add_arc_with_capacity(src,i,1)
  for j in r:arcs.append((g.add_arc_with_capacity(i,n+j,1),i,j))
 for j,c in enumerate(cap):g.add_arc_with_capacity(n+j,sink,c)
 assert g.solve(src,sink)==g.OPTIMAL
 if g.optimal_flow()!=n:return None
 a=[-1]*n
 for arc,i,j in arcs:
  if g.flow(arc):a[i]=j
 assert min(a)>=0
 return a
def sequential_witness(o,c,m,k):
 for reverse in (False,True):
  a=assignment([sorted({r[int(reverse)] for r in row}) for row in o],c[m:] if reverse else c[:m])
  if a is None:continue
  b=assignment([sorted({r[1-int(reverse)] for r in row if r[int(reverse)]==a[i]}) for i,row in enumerate(o)],c[:m] if reverse else c[m:])
  if b is not None:return list(zip(b,a)) if reverse else list(zip(a,b))
 return None
def state_bound(c,m,k):
 def counts(a):
  r=[1]
  for x in a:
   q=[0]*(len(r)+x)
   for i,v in enumerate(r):
    for j in range(x+1):q[i+j]+=v
   r=q
  return r
 a=counts(c[:m]);b=counts(c[m:]) if k else [1]*len(a)
 return sum(x*y for x,y in zip(a,b))
def infer(o,c,m,k,base=None,cp_budget=12):
 t=time.perf_counter();n=len(o);total=sum(map(len,o));attempt=[]
 def done(status,support,unknown=0,engine=None):
  return dict(status=status,support=support,unknown=unknown,engine=engine,attempt=attempt,ms=round((time.perf_counter()-t)*1000,2))
 if not o or any(not a for a in o):return done('inconsistent',set(),engine='empty_option')
 if sum(c[:m])!=n or (k and sum(c[m:])!=n):return done('unknown',set(),total,engine='unsupported_capacity')
 if not k:
  r=flow(o,c,m);return done(r['status'],r['support'],engine='flow_scc')
 # Detect Cartesian independence from option tables, not user supplied decomposition.
 mo=[sorted({a for a,b in row}) for row in o];so=[sorted({b for a,b in row}) for row in o]
 if all(len(set(row))==len(a)*len(b) for row,a,b in zip(o,mo,so)):
  a=flow([[(v,-1) for v in row] for row in mo],c[:m],m);b=flow([[(v,-1) for v in row] for row in so],c[m:],k)
  if a['status']=='inconsistent' or b['status']=='inconsistent':return done('inconsistent',set(),engine='cartesian_flow')
  aa=a['support'];bb=b['support'];support={(i,u,v) for i,row in enumerate(o) for u,v in row if (i,u,-1) in aa and (i,v,-1) in bb}
  return done('consistent',support,engine='cartesian_flow')
 # Safe projection relaxation: any full world projects to a valid single-resource matching.
 aa=flow([[(v,-1) for v in row] for row in mo],c[:m],m);bb=flow([[(v,-1) for v in row] for row in so],c[m:],k)
 if aa['status']=='inconsistent' or bb['status']=='inconsistent':return done('inconsistent',set(),engine='projection_flow')
 o=[[(u,v) for u,v in row if (i,u,-1) in aa['support'] and (i,v,-1) in bb['support']] for i,row in enumerate(o)]
 pruned=total-sum(map(len,o));total-=pruned;attempt.append('projection_excluded:'+str(pruned))
 if any(not row for row in o):return done('inconsistent',set(),engine='projection_flow')
 if base is None:
  base=sequential_witness(o,c,m,k);attempt.append('sequential_flow:'+('witness' if base is not None else 'failed'))
 if base is None:
  status,base=model_base(o,c,m,k);attempt.append('cp_feasible_witness:'+status)
  if status!='consistent':return done(status,set(),total if status=='unknown' else 0,engine='cp_witness')
 r=trades(o,c,m,k,base);attempt.append('local_trades:'+str(len(r['support'])))
 if not r['unresolved']:return done('consistent',r['support'],engine='local_trades')
 bound=state_bound(c,m,k)
 if bound<=250000 and bound*max(map(len,o))<=2000000:
  try:
   d=MDD(o,c,m,k);a=d.query();assert r['support']<=a['support'];return done(a['status'],a['support'],engine='mdd')
  except Limit:attempt.append('mdd_budget')
 else:attempt.append('mdd_skipped_state_bound')
 a=oracle(o,c,m,k,maxcalls=cp_budget)
 if a['status']!='unknown':
  assert r['support']<=a['support'];return done(a['status'],a['support'],engine='cp_support')
 p=r['support']|a['support'];return done('consistent' if len(p)==total else 'partial',p,total-len(p),engine='witness_union')
def run():
 rows=[]
 for n,m,k in [(16,4,4),(24,6,4),(60,8,6),(200,10,8),(1000,20,12),(5000,20,8)]:
  o,c,m,k=gen(n,m,k,101);r=infer(o,c,m,k);row=dict(profile='dense_joint_no_seed_plan',n=n,options=sum(map(len,o)),supported=len(r.pop('support')),**r);rows.append(row);print(json.dumps(row),flush=True)
 # dense Hall-reservation case: machine 0 reserved for first n/m ops; supplier options unrestricted.
 for n,m,k in [(16,4,4),(200,10,8),(2000,20,10)]:
  q=n//m;o=[[(a,b) for a in ([0] if i<q else range(m)) for b in range(k)] for i in range(n)]
  c=[q]*m+[n//k]*k;assert n%k==0
  r=infer(o,c,m,k);p=r.pop('support');truth={(i,a,b) for i,row in enumerate(o) for a,b in row if i<q or a!=0};assert p==truth and r['status']=='consistent'
  if n==16:
   ref=oracle(o,c,m,k,maxcalls=500);assert ref['status']=='consistent' and ref['support']==p
  row=dict(profile='dense_reserved_resource',n=n,options=sum(map(len,o)),density=round(sum(map(len,o))/(n*m*k),3),supported=len(p),impossible=sum(map(len,o))-len(p),**r);rows.append(row);print(json.dumps(row),flush=True)
 # Noncartesian dense restricted group; test independent reference; large budget fallback.
 for n,m,k in [(12,3,3),(60,6,5)]:
  rng=random.Random(64);q=n//m;opts=[]
  for i in range(n):
   a=i%m;b=i%k
   row=[(u,v) for u in ([0] if i% m==0 else range(m)) for v in range(k) if rng.random()<.85 or (u,v)==(a,b)]
   opts.append(row)
  c=[q]*m+[n//k]*k
  r=infer(opts,c,m,k,cp_budget=350 if n<=12 else 8);p=r.pop('support')
  if r['status']=='consistent':assert p=={(i,a,b) for i,row in enumerate(opts) for a,b in row if i%m==0 or a!=0}
  if n<=12:
   ref=oracle(opts,c,m,k,maxcalls=500);assert ref['status']=='consistent' and p==ref['support']
  row=dict(profile='dense_noncartesian_reserved',n=n,options=sum(map(len,opts)),density=round(sum(map(len,opts))/(n*m*k),3),supported=len(p),**r);rows.append(row);print(json.dumps(row),flush=True)
 (P/'r106-adaptive-results.json').write_text(json.dumps(rows,indent=2))
if __name__=='__main__':run()
