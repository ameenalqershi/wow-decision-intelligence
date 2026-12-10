import json,time,math,sys,resource
from pathlib import Path
from ortools.sat.python import cp_model
from ortools.linear_solver import pywraplp
from s05_stress import verify
P=Path(__file__).parent
def supply(c,t):return c['initial']+sum(q for r,q in c['receipts'] if r<=t)
def boundaries(c):return sorted(set([c['horizon']-1]+[r-1 for r,q in c['receipts'] if 0<r<c['horizon']]))
def cp(c,hint,seconds):
 t=time.perf_counter();m=cp_model.CpModel();H=c['horizon'];j=c['jobs']
 starts=[m.new_int_var(0,H-a['p'],f's{i}') for i,a in enumerate(j)]
 intervals=[m.new_fixed_size_interval_var(s,a['p'],f'i{i}') for i,(s,a) in enumerate(zip(starts,j))]
 m.add_no_overlap(intervals)
 for u in boundaries(c):
  b=[m.new_bool_var(f'b{i}_{u}') for i in range(len(j))]
  for s,l in zip(starts,b):
   m.add(s<=u).only_enforce_if(l);m.add(s>=u+1).only_enforce_if(l.Not())
  m.add(sum(a['q']*l for a,l in zip(j,b))<=supply(c,u))
  if hint is not None:
   for l,v in zip(b,hint):m.add_hint(l,int(v<=u))
 late=[m.new_int_var(0,H,f'T{i}') for i in range(len(j))]
 for s,a,l in zip(starts,j,late):m.add_max_equality(l,[0,s+a['p']-a['d']])
 m.minimize(sum(a['w']*l for a,l in zip(j,late)))
 if hint is not None:
  for s,v,a,l in zip(starts,hint,j,late):m.add_hint(s,v);m.add_hint(l,max(0,v+a['p']-a['d']))
  # Add hints for boundary flags too using name lookup at construction omitted.
 build=time.perf_counter()-t
 solver=cp_model.CpSolver();solver.parameters.num_search_workers=1;solver.parameters.random_seed=1;solver.parameters.max_time_in_seconds=seconds;solver.parameters.max_memory_in_mb=600
 t=time.perf_counter();r=solver.solve(m);elapsed=time.perf_counter()-t
 status=solver.status_name(r).lower();z=None;ss=None
 if r in (cp_model.OPTIMAL,cp_model.FEASIBLE):
  ss=[int(solver.value(s)) for s in starts];z=verify(c,ss);assert z==round(solver.objective_value)
 return dict(status=status,z=z,bound=solver.best_objective_bound if r!=cp_model.MODEL_INVALID else None,build_ms=round(build*1000,2),solve_ms=round(elapsed*1000,2),starts=ss,variables=len(m.proto.variables),constraints=len(m.proto.constraints))
def mip(c,name,hint,seconds):
 t=time.perf_counter();H=c['horizon'];j=c['jobs'];m=pywraplp.Solver.CreateSolver(name);assert m
 m.SetNumThreads(1);m.SetTimeLimit(int(seconds*1000))
 # Sparse construction with one capacity row per tick and one prefix row per receipt boundary.
 jobs=[m.Constraint(1,1) for a in j];cap=[m.Constraint(-m.infinity(),1) for u in range(H)]
 bs=boundaries(c);mat=[m.Constraint(-m.infinity(),supply(c,u)) for u in bs];obj=m.Objective();obj.SetMinimization()
 x=[];hintvars=[];hintvalues=[]
 for i,a in enumerate(j):
  for s in range(H-a['p']+1):
   v=m.BoolVar('');x.append((i,s,v));jobs[i].SetCoefficient(v,1)
   for u in range(s,s+a['p']):cap[u].SetCoefficient(v,1)
   for u,r in zip(bs,mat):
    if s<=u:r.SetCoefficient(v,a['q'])
   cost=a['w']*max(0,s+a['p']-a['d'])
   if cost:obj.SetCoefficient(v,cost)
   if hint is not None and s==hint[i]:hintvars.append(v);hintvalues.append(1)
 if hintvars:m.SetHint(hintvars,hintvalues)
 build=time.perf_counter()-t;t=time.perf_counter();r=m.Solve();elapsed=time.perf_counter()-t
 status={m.OPTIMAL:'optimal',m.FEASIBLE:'feasible',m.INFEASIBLE:'infeasible',m.NOT_SOLVED:'not_solved',m.ABNORMAL:'abnormal',m.UNBOUNDED:'unbounded'}.get(r,str(r));z=None;ss=None
 if r in (m.OPTIMAL,m.FEASIBLE):
  ss=[-1]*len(j)
  for i,s,v in x:
   if v.solution_value()>.5:ss[i]=s
  z=verify(c,ss);assert abs(z-obj.Value())<1e-4
 return dict(status=status,z=z,bound=obj.BestBound() if r in (m.OPTIMAL,m.FEASIBLE,m.NOT_SOLVED) else None,build_ms=round(build*1000,2),solve_ms=round(elapsed*1000,2),starts=ss,variables=m.NumVariables(),constraints=m.NumConstraints(),version=m.SolverVersion())
if __name__=='__main__':
 cid,engine=sys.argv[1:3];seconds=float(sys.argv[3]);cs={c['id']:c for c in json.loads((P/'s05-cases.json').read_text())};c=cs[cid];plans=json.loads((P/'s05-plans.json').read_text());baseline=next(r for r in json.loads((P/'s05-results.json').read_text()) if r['case']==cid)
 hint=next(p['starts'] for p in plans if p['case']==cid and p['method']==baseline['best_baseline'])
 r=cp(c,hint,seconds) if engine=='CP-SAT' else mip(c,engine,hint,seconds)
 r.update(case=cid,engine=engine,limit_s=seconds,hint_z=verify(c,hint),peak_rss_kib=resource.getrusage(resource.RUSAGE_SELF).ru_maxrss)
 print('RESULT '+json.dumps(r),flush=True)
