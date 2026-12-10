import json,time,collections,random
from pathlib import Path
from ortools.sat.python import cp_model
from r108_diverse import gen,verify,PROFILES,propagate,certificate
from r108_jointcert import indexed
P=Path(__file__).parent
def replay(c,proof):
 rows,cap,nog=c;d=[set(range(len(r))) for r in rows];owner=collections.defaultdict(set)
 for i,r in enumerate(rows):
  for z in r:
   for k in z:owner[k].add(i)
 checks=0
 for step in proof:
  typ=step[0]
  if typ=='overload':
   k=step[1];assert sum(min(rows[i][j].get(k,0) for j in d[i]) for i in owner[k])>cap[k];return d,True,checks+1
  if typ=='capacity':
   k,bad=step[1:];low={i:min(rows[i][j].get(k,0) for j in d[i]) for i in owner[k]};total=sum(low.values())
   for i,j in bad:assert j in d[i] and total-low[i]+rows[i][j].get(k,0)>cap[k];checks+=1
   for i,j in bad:d[i].remove(j)
  else:
   ix,i,bad=step[1:];cl=dict(nog[ix]);assert set(bad)<=d[i]&cl[i] and all(d[j]<=a for j,a in cl.items() if j!=i)
   d[i].difference_update(bad);checks+=len(bad)
  if not all(d):return d,True,checks
 return d,False,checks
def hybrid(c,seconds=2,limit=4,maxcalls=100):
 t=time.perf_counter();rows,cap,nog=c;n=len(rows);d,proof,bad=indexed(c);dd,bb,checks=replay(c,proof);assert d==dd and bad==bb
 allkeys={(i,j) for i,r in enumerate(rows) for j in range(len(r))};live={(i,j) for i,a in enumerate(d) for j in a};no=allkeys-live
 pruned=len(no);prep=round((time.perf_counter()-t)*1000,2)
 if bad:return dict(possible=0,impossible=len(allkeys),unknown=0,prep_ms=prep,proof_checks=checks,calls=0,ms=prep)
 m=cp_model.CpModel();x={k:m.new_bool_var('') for k in sorted(live)};rs=collections.defaultdict(list)
 for i,a in enumerate(d):
  m.add_exactly_one([x[i,j] for j in a])
  for j in a:
   for k,v in rows[i][j].items():rs[k].append(v*x[i,j])
 for k,a in rs.items():m.add(sum(a)<=cap[k])
 for cl in nog:m.add(sum(x[i,j] for i,a in cl for j in d[i]&a)<=len(cl)-1)
 s=cp_model.CpSolver();s.parameters.num_search_workers=1;s.parameters.max_time_in_seconds=seconds
 owner=[[] for _ in rows]
 for cl in nog:
  for i,a in cl:owner[i].append(cl)
 p=set();calls=0;witnesses=0;cp_no=0
 # First solve with no objective; then coverage objectives, or force unresolved options individually.
 while len(p)+len(no)<len(allkeys) and calls<maxcalls and time.perf_counter()-t<limit:
  u=live-p-no;z=m.new_bool_var('');m.add_bool_or([x[k] for k in u]).only_enforce_if(z);m.add_assumption(z)
  if calls:m.maximize(sum(x[k] for k in u))
  st=s.solve(m);calls+=1;m.clear_assumptions();m.add(z==0)
  if st==cp_model.INFEASIBLE:cp_no+=len(u);no|=u;break
  if st not in (cp_model.OPTIMAL,cp_model.FEASIBLE):break
  plan=[next(j for j in a if s.value(x[i,j])) for i,a in enumerate(d)];assert verify(c,plan)
  p.update(enumerate(plan));witnesses+=1;use=collections.Counter()
  for i,j in enumerate(plan):use.update(rows[i][j])
  # Every local substitution is independently checked against original capacities and all affected clauses.
  for i,old in enumerate(plan):
   use.subtract(rows[i][old])
   for j in d[i]:
    if (i,j) in p or (i,j) in no:continue
    if any(use[k]+v>cap[k] for k,v in rows[i][j].items()):continue
    if any(all((j if v==i else plan[v]) in a for v,a in cl) for cl in owner[i]):continue
    # Exact delta certificate: original verified plan + changed option; unchanged constraints remain valid.
    q=plan.copy();q[i]=j
    if n<=60:assert verify(c,q)
    p.add((i,j));witnesses+=1
   use.update(rows[i][old])
 assert not p&no
 return dict(possible=len(p),impossible=len(no),unknown=len(allkeys-p-no),prep_ms=prep,proof_checks=checks,local_certified=pruned,solver_exclusions=cp_no,calls=calls,witnesses=witnesses,ms=round((time.perf_counter()-t)*1000,2))
def run():
 rows=[]
 for k,profile in enumerate(PROFILES):
  c=gen(60,9200+k,profile);r=hybrid(c,.45,2.0,40);row=dict(profile=profile,n=60,options=sum(map(len,c[0])),**r);rows.append(row);print(json.dumps(row),flush=True);(P/'r108-hybrid-results.json').write_text(json.dumps(rows,indent=2))
 for profile,n in [('weighted_multi_capacity',250),('multi_bom',500),('shift_calendar',1000)]:
  c=gen(n,12003,profile);r=hybrid(c,2,6,20);row=dict(profile=profile,n=n,options=sum(map(len,c[0])),**r);rows.append(row);print(json.dumps(row),flush=True);(P/'r108-hybrid-results.json').write_text(json.dumps(rows,indent=2))
if __name__=='__main__':run()
